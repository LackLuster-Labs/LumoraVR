// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

namespace Lumora.Audio;

// a players own decoder for a streamed clip, the clip stream thread keeps it about 2 s ahead of the players last read
// the mixer copies a needed block into one of three pins once and reads every frame from there, no lock, no wait, a
// block mid-rewrite is missed and plays as silence
// a seek costs the gap until the decode thread gets there, a few ms -xlinka
internal sealed class StreamedClipTap : ClipTap
{
    public const int BlockShift = 12;
    public const int BlockFrames = 1 << BlockShift;

    // about two seconds at 48 kHz, which a stall of the decode thread has to outlast
    private const int AheadBlocks = 24;
    private const int SlotCount = AheadBlocks + 8;
    private const int PinCount = 3;
    private const int RetryEvery = 64;

    private readonly StreamedClip _clip;
    private readonly int _stored;
    private readonly float[]? _fold;
    private readonly int _frames;
    private readonly int _blocks;
    private readonly ClipBlock[] _slots;

    // mixer side
    private readonly float[][] _pins;
    private readonly int[] _pinBlocks = { -1, -1, -1 };
    private readonly int[] _pinFrames = new int[PinCount];
    private int _lastPin;
    private int _nextPin;
    private int _missingBlock = -1;
    private int _retry;
    private long _missed;

    private volatile int _expected;
    private volatile bool _loop;
    private volatile bool _closed;

    // 0 = kept until disposed, else the decode thread drops it once nothing read it for this long
    private readonly long _idleTicks;
    private long _touched = System.Diagnostics.Stopwatch.GetTimestamp();

    // decode thread side
    private ClipDecoder? _decoder;
    private Task<Stream?>? _opening;
    private float[]? _decodeBuffer;
    private int _decoded;
    private int _seeks;

    public StreamedClipTap(StreamedClip clip, double idleSeconds = 0)
    {
        _clip = clip;
        _idleTicks = (long)(idleSeconds * System.Diagnostics.Stopwatch.Frequency);
        _stored = Math.Min(clip.Channels, WideSample.MaxChannels);
        _fold = AudioClipData.StereoFold(_stored, clip.ChannelMask);
        _frames = clip.FrameCount;
        _blocks = (int)(((long)_frames + BlockFrames - 1) >> BlockShift);
        _slots = new ClipBlock[SlotCount];
        for (int i = 0; i < SlotCount; i++)
            _slots[i] = new ClipBlock(BlockFrames * _stored);
        _pins = new float[PinCount][];
        for (int i = 0; i < PinCount; i++)
            _pins[i] = new float[BlockFrames * _stored];
        ClipStreamPump.Add(this);
    }

    public override bool IsStreamed => true;

    public override long Missed => Interlocked.Read(ref _missed);

    public int DecodedBlocks => Volatile.Read(ref _decoded);

    public int Seeks => Volatile.Read(ref _seeks);

    public string? Failure { get; private set; }

    internal bool IsClosed => _closed;

    public void Touch() => Volatile.Write(ref _touched, System.Diagnostics.Stopwatch.GetTimestamp());

    // MIXER

    public override StereoSample FrameAt(int frame)
    {
        if ((uint)frame >= (uint)_frames)
            return default;
        int block = frame >> BlockShift;
        int pin = _lastPin;
        if (_pinBlocks[pin] != block)
        {
            pin = PinOf(block);
            if (pin < 0)
                pin = Pin(block, true);
            if (pin < 0)
            {
                _missed++;
                return default;
            }
            _lastPin = pin;
        }
        int at = frame - (block << BlockShift);
        if (at >= _pinFrames[pin])
            return default;
        var samples = _pins[pin];
        return _stored switch
        {
            1 => new StereoSample(samples[at]),
            2 => new StereoSample(samples[2 * at], samples[2 * at + 1]),
            _ => AudioClipData.Fold(samples, at * _stored, _stored, _fold!),
        };
    }

    public override WideSample WideFrameAt(int frame)
    {
        if ((uint)frame >= (uint)_frames)
            return default;
        int block = frame >> BlockShift;
        int pin = _lastPin;
        if (_pinBlocks[pin] != block)
        {
            pin = PinOf(block);
            if (pin < 0)
                pin = Pin(block, true);
            if (pin < 0)
            {
                _missed++;
                return default;
            }
            _lastPin = pin;
        }
        int at = frame - (block << BlockShift);
        if (at >= _pinFrames[pin])
            return default;
        return AudioClipData.Wide(_pins[pin], at * _stored, _stored);
    }

    public override bool Ready(int frame)
    {
        if ((uint)frame >= (uint)_frames)
            return true;
        int block = frame >> BlockShift;
        return PinOf(block) >= 0 || Pin(block, false) >= 0;
    }

    public override void Expect(int frame, bool loop)
    {
        _loop = loop;
        if (_expected != frame)
        {
            _expected = Math.Clamp(frame, 0, Math.Max(0, _frames - 1));
            ClipStreamPump.Wake();
        }
    }

    private int PinOf(int block)
    {
        for (int i = 0; i < PinCount; i++)
        {
            if (_pinBlocks[i] == block)
                return i;
        }
        return -1;
    }

    // throttled = a frame read only asks again every so often while its block is missing
    private int Pin(int block, bool throttled)
    {
        if (throttled && block == _missingBlock && --_retry > 0)
            return -1;
        _expected = block << BlockShift;
        ClipStreamPump.Wake();

        int pin = _nextPin;
        if (pin == _lastPin)
            pin = (pin + 1) % PinCount;
        _nextPin = (pin + 1) % PinCount;

        for (int i = 0; i < SlotCount; i++)
        {
            var slot = _slots[i];
            int version = Volatile.Read(ref slot.Version);
            if ((version & 1) != 0 || Volatile.Read(ref slot.Block) != block)
                continue;
            int frames = slot.Frames;
            Array.Copy(slot.Samples, _pins[pin], frames * _stored);
            Interlocked.MemoryBarrier();
            if (Volatile.Read(ref slot.Version) != version)
                break;
            _pinBlocks[pin] = block;
            _pinFrames[pin] = frames;
            _missingBlock = -1;
            return pin;
        }
        _missingBlock = block;
        _retry = RetryEvery;
        return -1;
    }

    public override void Dispose()
    {
        _closed = true;
        ClipStreamPump.Wake();
    }

    // DECODE THREAD

    // one step, open or decode the first missing block ahead of the reader. false if there was nothing to do
    internal bool Pump()
    {
        if (_closed || Failure != null)
            return false;
        if (_idleTicks > 0 && System.Diagnostics.Stopwatch.GetTimestamp() - Volatile.Read(ref _touched) > _idleTicks)
        {
            _closed = true;
            return false;
        }
        if (_decoder == null)
            return Open();

        int expected = _expected;
        bool loop = _loop;
        int first = Math.Clamp(expected >> BlockShift, 0, Math.Max(0, _blocks - 1));
        for (int k = 0; k <= AheadBlocks; k++)
        {
            int block = first + k;
            if (block >= _blocks)
            {
                if (!loop)
                    break;
                block -= _blocks;
                if (block >= first)
                    break;
            }
            if (Holds(block))
                continue;
            Decode(block, first, loop);
            return true;
        }
        return false;
    }

    private bool Open()
    {
        if (_opening == null)
        {
            var clip = _clip;
            _opening = Task.Run(clip.OpenAsync);
            return false;
        }
        if (!_opening.IsCompleted)
            return false;
        var stream = _opening.IsCompletedSuccessfully ? _opening.Result : null;
        if (stream == null)
        {
            Failure = _opening.Exception?.GetBaseException().Message ?? "the clip's file could not be opened";
            return false;
        }
        try
        {
            _decoder = _clip.CreateDecoder(stream);
        }
        catch (Exception ex)
        {
            stream.Dispose();
            Failure = ex.Message;
            return false;
        }
        return true;
    }

    private bool Holds(int block)
    {
        for (int i = 0; i < SlotCount; i++)
        {
            if (Volatile.Read(ref _slots[i].Block) == block)
                return true;
        }
        return false;
    }

    private void Decode(int block, int first, bool loop)
    {
        var decoder = _decoder!;
        long start = (long)block << BlockShift;
        if (decoder.Position != start)
        {
            decoder.Seek(start);
            _seeks++;
        }

        int channels = _clip.Channels;
        int want = (int)Math.Min(BlockFrames, _frames - start);
        var buffer = _decodeBuffer ??= new float[BlockFrames * channels];
        int got = 0;
        try
        {
            while (got < want)
            {
                int read = decoder.Read(buffer.AsSpan(got * channels, (want - got) * channels));
                if (read <= 0)
                    break;
                got += read;
            }
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or ObjectDisposedException or InvalidOperationException
                                       or IndexOutOfRangeException or ArgumentException)
        {
            // damaged stretch plays as silence, the next block seeks past it
            decoder.Seek(start + BlockFrames);
        }

        var slot = Victim(first, loop);
        Interlocked.Increment(ref slot.Version);
        Volatile.Write(ref slot.Block, block);
        var into = slot.Samples;
        if (channels == _stored)
        {
            buffer.AsSpan(0, got * channels).CopyTo(into);
        }
        else
        {
            // past eight channels just the first eight
            for (int i = 0; i < got; i++)
                buffer.AsSpan(i * channels, _stored).CopyTo(into.AsSpan(i * _stored, _stored));
        }
        // what the file came up short of is silence, not whatever the slot held before
        if (got < want)
            Array.Clear(into, got * _stored, (want - got) * _stored);
        slot.Frames = want;
        Interlocked.Increment(ref slot.Version);
        Interlocked.Increment(ref _decoded);
    }

    // free slot, else the one furthest outside the reader's window
    private ClipBlock Victim(int first, bool loop)
    {
        ClipBlock? best = null;
        long bestScore = long.MinValue;
        for (int i = 0; i < SlotCount; i++)
        {
            var slot = _slots[i];
            int block = Volatile.Read(ref slot.Block);
            if (block < 0)
                return slot;
            long ahead = block - first;
            if (loop && ahead < -2)
                ahead += _blocks;
            bool inside = ahead >= -2 && ahead <= AheadBlocks;
            long score = inside ? -1_000_000 + ahead : ahead < 0 ? 1_000_000 - ahead : ahead;
            if (score > bestScore)
            {
                bestScore = score;
                best = slot;
            }
        }
        return best!;
    }

    internal void Release()
    {
        try
        {
            _decoder?.Dispose();
        }
        catch (Exception ex) when (ex is IOException or ObjectDisposedException)
        {
        }
        _decoder = null;
        var opening = _opening;
        if (opening != null && !opening.IsCompleted)
            opening.ContinueWith(t => { if (t.IsCompletedSuccessfully) t.Result?.Dispose(); }, TaskScheduler.Default);
    }

    internal void Fail(Exception ex) => Failure = ex.Message;
}
