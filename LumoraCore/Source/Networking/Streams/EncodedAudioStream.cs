// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.IO;
using Lumora.Audio;
using Lumora.Core.Networking.Sync;

namespace Lumora.Core.Networking.Streams;

// sequence counts transmitted packets only so gaps mean loss rather than silence
// conceal short gaps and restart decoding past the concealment cap - xlinka
public abstract class EncodedAudioStream : AudioStream
{
    // past this concealment just makes up speech. at 20 ms frames thats a third of a second, already generous
    public const int MaxConcealedFrames = 16;

    // more in one tick is a stall, encoding it all just pushes the latency onto listeners
    // not lower cos capture arrives per frame and a 10 fps frame already brings five
    public const int MaxFramesPerEncode = 8;

    // cap on what one message can claim to carry so a hostile or corrupt frame cant walk the decoder off its buffer
    public const int MaxPacketsPerMessage = 32;

    public const float DefaultMinimumVolume = 0.005f;

    public readonly Sync<float> MinimumVolume = new();

    // owner side
    private long _encodePosition;
    private int _packetIndex;
    private bool _encodePositionValid;

    // ENCODING DOES NOT BELONG ON THE SYNC THREAD
    // codec time there turns into jitter on fucking everything, not just audio. pool thread encodes, sync thread
    // copies bytes
    // one encode in flight, a second could only produce packets out of order -xlinka
    private readonly System.Collections.Concurrent.ConcurrentQueue<EncodedPacket> _ready = new();
    private readonly System.Collections.Concurrent.ConcurrentQueue<byte[]> _bufferPool = new();
    private int _encodeInFlight;
    private volatile int _readyCount;
    private volatile bool _encodeStopped;
    // set under CodecLock on dispose
    private bool _disposed;

    // codec isnt bloody thread safe. guards every use and rebuild, pool thread encoding vs world thread swapping
    // bitrate or
    // channel count underneath
    protected readonly object CodecLock = new();

    private readonly struct EncodedPacket
    {
        public readonly int Index;
        public readonly byte[] Data;
        public readonly int Length;
        // stopwatch time it was encoded, never before its last sample was captured
        public readonly long At;

        public EncodedPacket(int index, byte[] data, int length, long at)
        {
            Index = index;
            Data = data;
            Length = length;
            At = at;
        }
    }

    // receiver side
    private int _expectedIndex;
    private bool _hasExpectedIndex;
    // sender timeline in samples, decoded audio plus lost frames, never local concealment
    private long _mediaSamples;
    // frames the mixer concealed since the last decoded one, under CodecLock
    private int _concealedAhead;
    private volatile bool _receiving;

    // off while this machine isnt a receiver of this voice. the host gets every packet but only decodes what it
    // would be sent at its own spot
    // skipped packets are read past, never decoded, and turning back on starts fresh -xlinka
    public volatile bool Heard = true;
    private bool _skipping;

    private byte[] _packetScratch = Array.Empty<byte>();
    private StereoSample[] _frameScratch = Array.Empty<StereoSample>();
    // encode worker only, separate from the one above
    private StereoSample[] _encodeFrameScratch = Array.Empty<StereoSample>();
    private StereoSample[] _decodeScratch = Array.Empty<StereoSample>();
    // mixer's scratch, sized on the sync thread so the audio thread never resizes it
    private StereoSample[] _concealScratch = Array.Empty<StereoSample>();

    // MinimumVolume mirror, the gate runs on the capture thread
    private volatile float _minimumVolume = DefaultMinimumVolume;

    // seconds quiet blocks keep going after the last loud one, so a dip inside a word isn't cut
    private const float SilenceHangover = 0.1f;

    // capture thread. starts past the hangover so an open microphone sends nothing till speech
    private int _quietSamples = int.MaxValue / 2;

    // samples per channel per codec frame. plain field not a sync read, capture and sync threads both need it
    // subclass mirrors it from its settings on the world thread
    protected int FrameSizeSamples { get; set; } = 960;

    protected abstract int MaxPacketBytes { get; }

    // all four run under CodecLock. encode on the pool thread, decode on sync, concealment on sync or the mixer's
    protected abstract int EncodeFrame(ReadOnlySpan<StereoSample> frame, Span<byte> packet);
    protected abstract int DecodeFrame(ReadOnlySpan<byte> packet, Span<StereoSample> samples);
    protected abstract int ConcealFrame(int frameSize, Span<StereoSample> samples);
    protected abstract void ResetCodecs();

    // CAPTURE THREAD. after the hangover the part-built frame gets finished from the blocks head or its first half
    // sits in the ring and turns up as a stale fragment. a frame-boundary wait keeps silence going out for seconds, ffs -xlinka
    public override void Write(ReadOnlySpan<StereoSample> samples)
    {
        if (samples.IsEmpty)
            return;

        float peak = 0f;
        for (int i = 0; i < samples.Length; i++)
        {
            float amplitude = samples[i].AbsoluteAmplitude;
            if (amplitude > peak)
                peak = amplitude;
        }

        if (peak >= _minimumVolume)
        {
            _quietSamples = 0;
        }
        else
        {
            bool hangover = _quietSamples < SilenceHangover * SampleRate;
            _quietSamples = (int)System.Math.Min(int.MaxValue / 2, (long)_quietSamples + samples.Length);
            if (!hangover)
            {
                int owed = SamplesToFinishFrame;
                if (owed <= 0)
                    return;
                if (owed < samples.Length)
                    samples = samples.Slice(0, owed);
            }
        }

        PutSamples(samples);

        // captured here, encoded on a pool thread, sent on the sync thread. trigger here since new audio exists now
        // and nothing has to poll
        TriggerEncode();
    }

    // cheap enough per captured block, common case is one interlocked compare that finds an encode already running
    private void TriggerEncode()
    {
        if (!IsLocal || !HasWholeFrame)
            return;
        if (System.Threading.Interlocked.CompareExchange(ref _encodeInFlight, 1, 0) != 0)
            return;

        System.Threading.ThreadPool.UnsafeQueueUserWorkItem(static state => ((EncodedAudioStream)state!).RunEncode(), this);
    }

    private bool HasWholeFrame
    {
        get
        {
            int frameSize = FrameSizeSamples;
            if (frameSize <= 0 || !_encodePositionValid)
                return false;
            return WriteHead - _encodePosition >= frameSize;
        }
    }

    // POOL THREAD
    private void RunEncode()
    {
        try
        {
            int guard = 0;
            while (IsLocal && !_encodeStopped && HasWholeFrame && guard++ < MaxFramesPerEncode * 4)
            {
                // anything still waiting to send is backlog, adding to it only delays the voice. stop and let the
                // sync thread catch up
                if (_readyCount >= MaxFramesPerEncode)
                    break;

                int frameSize = FrameSizeSamples;
                if (frameSize <= 0)
                    break;

                long oldest = OldestAvailableSample;
                if (_encodePosition < oldest)
                    _encodePosition = oldest;

                long pendingFrames = (WriteHead - _encodePosition) / frameSize;
                if (pendingFrames > MaxFramesPerEncode)
                    _encodePosition += (pendingFrames - MaxFramesPerEncode) * frameSize;

                EnsureCapacity(ref _encodeFrameScratch, frameSize);
                var frame = _encodeFrameScratch.AsSpan(0, frameSize);
                int taken = TakeSamples(frame, ref _encodePosition);
                if (taken < frameSize)
                    frame.Slice(taken).Clear();

                var buffer = RentBuffer();
                int length = 0;
                try
                {
                    lock (CodecLock)
                        length = EncodeFrame(frame, buffer);
                }
                catch (Exception ex)
                {
                    Logging.Logger.Warn($"EncodedAudioStream: encode failed, dropping a frame: {ex.Message}");
                    length = 0;
                }

                if (length < 0 || length > buffer.Length)
                    length = 0;

                // queued even on failure, receiver sees the index with no payload and counts one lost frame or
                // everything after it loses sync
                _ready.Enqueue(new EncodedPacket(_packetIndex++, buffer, length, System.Diagnostics.Stopwatch.GetTimestamp()));
                System.Threading.Interlocked.Increment(ref _readyCount);
            }
        }
        catch (Exception ex)
        {
            Logging.Logger.Error($"EncodedAudioStream: the encode worker threw: {ex}");
        }
        finally
        {
            System.Threading.Volatile.Write(ref _encodeInFlight, 0);
            // a block that arrived while this finished saw the flag still set and skipped the trigger, so check once more here
            if (HasWholeFrame && _readyCount < MaxFramesPerEncode)
                TriggerEncode();
        }
    }

    private byte[] RentBuffer()
    {
        if (_bufferPool.TryDequeue(out var buffer) && buffer.Length >= MaxPacketBytes)
            return buffer;
        return new byte[MaxPacketBytes];
    }

    private void ReturnBuffer(byte[] buffer)
    {
        // queue is bounded at MaxFramesPerEncode, a few spare buffers is plenty
        if (_bufferPool.Count < MaxFramesPerEncode * 2)
            _bufferPool.Enqueue(buffer);
    }

    // samples the part-built frame still needs, 0 when the ring ends on a frame boundary
    private int SamplesToFinishFrame
    {
        get
        {
            int frameSize = FrameSizeSamples;
            if (frameSize <= 0 || !_encodePositionValid)
                return 0;
            long pending = WriteHead - _encodePosition;
            if (pending <= 0)
                return 0;
            int part = (int)(pending % frameSize);
            return part == 0 ? 0 : frameSize - part;
        }
    }

    public void FlushEncoder()
    {
        _encodePosition = WriteHead;
        _encodePositionValid = true;
        _quietSamples = int.MaxValue / 2;
        while (_ready.TryDequeue(out var stale))
        {
            System.Threading.Interlocked.Decrement(ref _readyCount);
            ReturnBuffer(stale.Data);
        }
        lock (CodecLock)
            ResetCodecs();
    }

    // SYNC THREAD. once per tick per stream
    public override bool IsExplicitUpdatePoint(ulong timePoint)
    {
        if (!IsLocal)
            return false;

        int frameSize = FrameSizeSamples;
        if (frameSize <= 0)
            return false;

        long head = WriteHead;
        if (!_encodePositionValid)
        {
            _encodePosition = head;
            _encodePositionValid = true;
            return false;
        }

        // send if a packet is encoded and a frame has passed it. captured but unencoded audio counts too, only to start
        // a worker, the send carries whatever is ready by then
        if (_readyCount > 0 && _ready.TryPeek(out var first) && Passed(first))
            return true;

        if (head - _encodePosition >= frameSize)
        {
            TriggerEncode();
            return false;
        }

        return false;
    }

    // SENT ONLY WHAT A FRAME HAS PASSED
    // muted means nothing is sent. a mute or push to talk is read in the input pass and acted on by the frame after it,
    // so audio captured after a frame's input pass waits here if that frame ran late, till the next frame has looked,
    // then goes or gets flushed. a frame on time sends up to a grace past its pass, so normal play never waits, see
    // MicTalk.SendGraceTicks
    // nothing gates a stream till its capture owner first calls GateAt, a stream without one sends as it always did -xlinka
    private long _gatedAt;
    private long _gateGrace;
    private long _gateInput;
    private int _gateRepeats;

    // world thread, once a frame, the input pass time the capture state was just decided on, 0 when there is no input
    // pass. one that stopped moving cant change the state any more, gating on it would only silence the voice
    public void GateAt(long inputAt)
    {
        if (inputAt == _gateInput)
            _gateRepeats++;
        else
        {
            _gateInput = inputAt;
            _gateRepeats = 0;
        }
        System.Threading.Volatile.Write(ref _gateGrace, Lumora.Core.Audio.MicTalk.SendGraceTicks);
        System.Threading.Volatile.Write(ref _gatedAt, inputAt <= 0 || _gateRepeats >= 3 ? 0 : inputAt);
    }

    private bool Passed(in EncodedPacket packet)
    {
        long at = System.Threading.Volatile.Read(ref _gatedAt);
        if (at == 0)
            return true;
        long grace = System.Threading.Volatile.Read(ref _gateGrace);
        long until = System.Diagnostics.Stopwatch.GetTimestamp() - at > grace ? at : at + grace;
        return packet.At <= until;
    }

    // SYNC THREAD. copy only, the packets were built on a pool thread during the rest of the tick
    // taken first and the count written after, so a queue changing underneath never leaves a count the packets after
    // it dont fill -xlinka
    public override void Encode(BinaryWriter writer)
    {
        if (!_encodePositionValid)
        {
            _encodePosition = WriteHead;
            _encodePositionValid = true;
        }

        var taken = _taken;
        int count = 0;
        // one reader, what the peek saw is what the dequeue takes
        while (count < taken.Length && _ready.TryPeek(out var head) && Passed(head) && _ready.TryDequeue(out var packet))
        {
            System.Threading.Interlocked.Decrement(ref _readyCount);
            taken[count++] = packet;
        }

        writer.Write7BitEncodedInt(count);

        for (int i = 0; i < count; i++)
        {
            var packet = taken[i];
            taken[i] = default;
            writer.Write7BitEncodedInt(packet.Index);
            writer.Write7BitEncodedInt(packet.Length);
            if (packet.Length > 0)
                writer.Write(packet.Data, 0, packet.Length);

            ReturnBuffer(packet.Data);
        }

        // more audio may have landed meanwhile, or audio is here but not encoded yet, the worker might have finished
        // between the send check and now. kick one, the next capture block could be a while
        TriggerEncode();
    }

    // sync thread only
    private readonly EncodedPacket[] _taken = new EncodedPacket[MaxFramesPerEncode];

    // SYNC THREAD, with or without the model lock, a voice plays as it lands while the world is busy. consume exactly
    // what Encode wrote, several streams share one message and the reader goes straight on to the next, piss easy to break
    public override void Decode(BinaryReader reader, StreamMessage message)
    {
        int count = reader.Read7BitEncodedInt();
        if (count < 0 || count > MaxPacketsPerMessage)
            throw new InvalidDataException($"Audio stream declared {count} packets (cap {MaxPacketsPerMessage}).");

        if (count == 0)
            return;

        int frameSize = FrameSizeSamples;
        EnsureCapacity(ref _decodeScratch, OpusVoiceDecoder.MaxFrameSize);
        EnsureCapacity(ref _packetScratch, MaxPacketBytes);
        long mediaStart = -1;

        for (int i = 0; i < count; i++)
        {
            int index = reader.Read7BitEncodedInt();
            int length = reader.Read7BitEncodedInt();
            if (length < 0 || length > MaxPacketBytes)
                throw new InvalidDataException($"Audio packet declared {length} bytes (cap {MaxPacketBytes}).");

            int read = length > 0 ? reader.Read(_packetScratch, 0, length) : 0;
            if (read < length)
                throw new InvalidDataException("Audio packet ended early.");

            // local owners stream is fed by capture not the wire. still consume the bytes so the rest of the group
            // decodes, just dont play them
            if (IsLocal)
                continue;
            if (!Heard)
            {
                _skipping = true;
                continue;
            }
            if (_skipping)
            {
                _skipping = false;
                lock (CodecLock)
                {
                    ResetCodecs();
                    _hasExpectedIndex = false;
                }
            }

            // mixer conceals under the same lock, decoder state is one timeline
            lock (CodecLock)
            {
                // the world can let the stream go while an early decode is in here, a decoder built after that leaks
                if (_disposed)
                    continue;
                EnsureCapacity(ref _concealScratch, OpusVoiceDecoder.MaxFrameSize);
                ConcealGap(index, frameSize);
                _expectedIndex = index + 1;
                _hasExpectedIndex = true;

                if (read == 0)
                {
                    _mediaSamples += frameSize;
                    continue;
                }

                if (mediaStart < 0)
                    mediaStart = _mediaSamples;

                int produced = 0;
                try
                {
                    produced = System.Math.Min(DecodeFrame(_packetScratch.AsSpan(0, read), _decodeScratch), _decodeScratch.Length);
                }
                catch (Exception ex)
                {
                    Logging.Logger.Warn($"EncodedAudioStream: decode failed, dropping a packet: {ex.Message}");
                    ResetCodecs();
                }

                if (produced > 0)
                {
                    _mediaSamples += produced;
                    _concealedAhead = 0;
                    PutDecoded(_decodeScratch.AsSpan(0, produced));
                }
            }
        }

        if (mediaStart >= 0)
            NoteArrival(message != null ? message.StreamTime : double.NaN, mediaStart);
    }

    private void ConcealGap(int index, int frameSize)
    {
        if (!_hasExpectedIndex || frameSize <= 0)
            return;

        int gap = index - _expectedIndex;
        if (gap <= 0)
        {
            if (gap < 0)
            {
                // out of order or a restarted sender, nothing to conceal toward. take the new index and let the codec
                // resettle on the next packet
                ResetCodecs();
            }
            return;
        }

        _mediaSamples += (long)gap * frameSize;

        if (gap > MaxConcealedFrames)
        {
            ResetCodecs();
            return;
        }

        // the mixer may have concealed some of these already
        for (int i = _concealedAhead; i < gap; i++)
        {
            int produced;
            try
            {
                produced = System.Math.Min(ConcealFrame(frameSize, _decodeScratch), _decodeScratch.Length);
            }
            catch
            {
                // concealment that won't run counts as a frame of silence, not a failed decode
                return;
            }
            if (produced > 0)
                PutDecoded(_decodeScratch.AsSpan(0, produced));
        }
    }

    // AUDIO THREAD. never waits for the codec
    // sender stops after a stretch under MinimumVolume so dry after a quiet frame, 2x for codec noise, isnt late
    protected override int ConcealUnderrun()
    {
        if (!_receiving || LastPeak < _minimumVolume * 2f || !System.Threading.Monitor.TryEnter(CodecLock))
            return 0;

        try
        {
            var scratch = _concealScratch;
            int frameSize = FrameSizeSamples;
            if (_concealedAhead >= MaxUnderrunConcealFrames || frameSize <= 0 || scratch.Length < frameSize)
                return 0;

            int produced = System.Math.Min(ConcealFrame(frameSize, scratch), scratch.Length);
            if (produced <= 0)
                return 0;

            _concealedAhead++;
            PutDecoded(scratch.AsSpan(0, produced));
            return produced;
        }
        catch
        {
            return 0;
        }
        finally
        {
            System.Threading.Monitor.Exit(CodecLock);
        }
    }

    protected override void OnWorldUpdate()
    {
        base.OnWorldUpdate();

        float minimum = MinimumVolume.Value;
        _minimumVolume = float.IsNaN(minimum) || minimum < 0f ? 0f : System.Math.Min(minimum, 1f);
        _receiving = !IsLocal;
    }

    protected override void OnInit()
    {
        base.OnInit();
        MinimumVolume.Value = DefaultMinimumVolume;
    }

    protected static void EnsureCapacity(ref StereoSample[] buffer, int length)
    {
        if (buffer.Length < length)
            buffer = new StereoSample[length];
    }

    protected static void EnsureCapacity(ref byte[] buffer, int length)
    {
        if (buffer.Length < length)
            buffer = new byte[length];
    }

    public override void Dispose()
    {
        // encode worker holds this stream so stop it before codec teardown. under the lock cos it might be inside the encoder
        _encodeStopped = true;
        while (_ready.TryDequeue(out _))
            System.Threading.Interlocked.Decrement(ref _readyCount);
        lock (CodecLock)
        {
            _disposed = true;
            ResetCodecs();
        }
        base.Dispose();
    }
}
