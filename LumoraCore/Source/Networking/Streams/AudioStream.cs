// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Lumora.Audio;
using Lumora.Core.Components.Audio;
using Lumora.Script;

namespace Lumora.Core.Networking.Streams;

// one ring, every entry point locks, none reads a sync member, WorldUpdate mirrors those into plain fields
// threads = world WorldUpdate, capture Write, sync Encode and Decode, audio Read and IsActive
// target = 95th percentile lateness over 2 s plus one mixer block, 20 to 120 ms, at least MinimumBufferDelay -xlinka
public abstract class AudioStream : Stream, IWorldAudioFeed
{
    public const int DefaultBufferSize = 12000;
    public const int MinBufferSize = 2048;
    public const int MaxBufferSize = 192000;

    public const float DefaultMinimumBufferDelay = 0.02f;
    public const float MaxMinimumBufferDelay = 2f;

    public const int MaxUnderrunConcealFrames = 2;

    // seconds
    private const double MinTargetDelay = 0.02;
    private const double MaxTargetDelay = 0.12;
    private const float InitialTargetDelay = 0.04f;
    private const double TargetMargin = 0.01;
    private const double JitterWindow = 2.0;
    private const int JitterHistory = 256;
    private const int MinJitterSamples = 10;
    // sender clock moving this much past the audio between two messages = a pause, not a slow network. silence is never sent
    private const double SenderPause = 0.05;
    private const double SameBurst = 0.002;
    private const double CatchUpExcess = 0.03;
    private const double CatchUpHold = 0.2;
    // speed-up per second of excess, 2% at 40 ms over target, 10% from 200 ms
    private const double CatchUpGain = 0.5;
    private const double MinCatchUpSpeed = 0.02;
    private const double MaxCatchUpSpeed = 0.10;
    // A STALL'S BACKLOG IS NOT DRIFT
    // a collection here stops the mixer with the ring, then the packets held up on the way land in one go. at 10% the
    // 200 ms that leaves took five seconds to play out, the voice behind the mouth the whole time. past this it starts
    // at once and goes up to a quarter, still whole periods, never a jump -xlinka
    private const double BurstExcess = 0.08;
    private const double BurstCatchUpGain = 1.25;
    private const double MaxBurstCatchUpSpeed = 0.25;

    public readonly Sync<int> BufferSize = new();
    [Quantity(typeof(TimeKind))]
    public readonly Sync<float> MinimumBufferDelay = new();

    private readonly object _bufferLock = new object();

    private CircularAudioBuffer<StereoSample>? _buffer;
    private long _readPosition;
    private long _missedSamples;
    private bool _buffering = true;
    private bool _receivedData;

    // audio thread, under the buffer lock
    private bool _catchingUp;
    private int _aboveTargetSamples;
    private double _skipOwed;
    private long _playbackIndex;

    // mirrors of the sync members above for threads that can't touch them
    private volatile int _capacity = DefaultBufferSize;
    private volatile float _minimumDelaySeconds = DefaultMinimumBufferDelay;
    private volatile float _lastPeak;
    private volatile int _sampleRate = AudioSimulator.DefaultSampleRate;
    private volatile float _targetDelaySeconds = InitialTargetDelay;

    // decode thread only
    private double[]? _arrivalTimes;
    private double[]? _arrivalDelays;
    private int[]? _arrivalRuns;
    private bool[]? _arrivalCounted;
    private double[]? _jitterScratch;
    private int _arrivalHead;
    private int _arrivalCount;
    private int _arrivalRun;
    private double _lastSenderLead;
    private double _lastArrival;

    // receiver side, raised after decoded or concealed samples land in the ring. firstIndex = ring global index of
    // samples[0]
    // usually sync thread, mixer thread when concealing a late frame. calls never overlap, indices only grow
    // span is scratch, copy what you keep and never block in here -xlinka
    public delegate void DecodedAudioHandler(AudioStream stream, ReadOnlySpan<StereoSample> samples, long firstIndex);

    public event DecodedAudioHandler? SamplesDecoded;

    public override bool HasValidData => _receivedData || IsLocal;

    // deliberately NOT periodic, ticking through silence pays a reference id and a zero per tick per user
    // sends when a whole frame is ready, reported by the encoded subclass, so silence costs nothing -xlinka
    public override uint Period => 0;

    public override uint Phase => 0;

    public override bool IsExplicitUpdatePoint(ulong timePoint) => false;

    public virtual int ChannelCount => 2;

    // total samples ever written, also the write head's global index
    public long Samples
    {
        get
        {
            lock (_bufferLock)
                return _buffer?.GlobalIndex ?? 0L;
        }
    }

    public int UnreadSamples
    {
        get
        {
            lock (_bufferLock)
                return _buffer?.AvailableSamples(_readPosition) ?? 0;
        }
    }

    public long MissedSamples
    {
        get
        {
            lock (_bufferLock)
                return _missedSamples;
        }
    }

    public bool IsBuffering
    {
        get
        {
            lock (_bufferLock)
                return _buffering;
        }
    }

    // ring global index the mixer reads next, any thread
    public long PlaybackIndex => System.Threading.Interlocked.Read(ref _playbackIndex);

    // mirrored from the mixer, ring indices are samples at this rate
    public int SampleRate => _sampleRate;

    // AUDIO THREAD. locks only around a memcpy-shaped loop the other three threads also hold briefly, nothing under
    // it waits on anything
    public bool IsActive
    {
        get
        {
            if (IsDestroyed)
                return false;
            var buffer = _buffer;
            if (buffer == null)
                return false;
            return !_buffering || buffer.AvailableSamples(_readPosition) > 0;
        }
    }

    public void Read(Span<StereoSample> target, AudioSimulator simulator)
    {
        if (target.IsEmpty)
            return;

        try
        {
            int rate = simulator != null ? simulator.SampleRate : AudioSimulator.DefaultSampleRate;
            _sampleRate = rate;

            int filled = ReadBuffered(target, rate);
            // outside the buffer lock, concealing raises SamplesDecoded
            for (int i = 0; filled >= 0 && filled < target.Length && i < MaxUnderrunConcealFrames; i++)
            {
                if (ConcealUnderrun() <= 0)
                    break;
                filled = ReadMore(target, filled);
            }

            if (filled >= 0 && filled < target.Length)
                EndUnderrun(target, filled);
        }
        catch
        {
            target.Clear();
        }
    }

    // samples read, -1 while waiting for the target with target cleared
    private int ReadBuffered(Span<StereoSample> target, int rate)
    {
        lock (_bufferLock)
        {
            var buffer = _buffer;
            if (buffer == null)
            {
                target.Clear();
                return -1;
            }

            if (_readPosition < buffer.StartGlobalIndex)
                _readPosition = buffer.StartGlobalIndex;

            int available = buffer.AvailableSamples(_readPosition);
            int wanted = System.Math.Max((int)(_targetDelaySeconds * rate), (int)(_minimumDelaySeconds * rate));
            if (_buffering)
            {
                if (available < wanted)
                {
                    target.Clear();
                    PublishPlaybackIndex();
                    return -1;
                }
                _buffering = false;
                _catchingUp = false;
                _aboveTargetSamples = 0;
            }

            double speed = CatchUpSpeed(available, wanted, target.Length, rate);
            int read = speed > 0.0
                ? ReadCatchingUp(buffer, target, speed, available - wanted, rate)
                : buffer.Read(target, ref _readPosition);

            PublishPlaybackIndex();
            return read;
        }
    }

    // a stall leaves the ring late so periods of the wave get left out till it isnt. reading faster would make a
    // higher voice -xlinka
    private int ReadCatchingUp(CircularAudioBuffer<StereoSample> buffer, Span<StereoSample> target, double speed, int excess, int rate)
    {
        _skipOwed += target.Length * speed;
        if (_skipOwed >= PeriodSkip.ShortestSkip(rate)
            && PeriodSkip.TryRead(buffer, target, ref _readPosition, rate, excess, out int read, out int skipped))
        {
            _skipOwed -= skipped;
            return read;
        }
        return buffer.Read(target, ref _readPosition);
    }

    private double CatchUpSpeed(int available, int wanted, int block, int rate)
    {
        double excess = (available - wanted) / (double)rate;
        if (_catchingUp)
        {
            if (available - wanted >= PeriodSkip.ShortestSkip(rate))
                return CatchUpRate(excess);
            _catchingUp = false;
            _aboveTargetSamples = 0;
            _skipOwed = 0.0;
            return 0.0;
        }

        if (excess <= CatchUpExcess)
        {
            _aboveTargetSamples = 0;
            return 0.0;
        }

        _aboveTargetSamples += block;
        if (_aboveTargetSamples < CatchUpHold * rate && excess < BurstExcess)
            return 0.0;

        _catchingUp = true;
        _skipOwed = 0.0;
        return CatchUpRate(excess);
    }

    // under BurstExcess exactly as before, so normal play never hears this
    private static double CatchUpRate(double excess) => excess >= BurstExcess
        ? System.Math.Clamp(excess * BurstCatchUpGain, MaxCatchUpSpeed, MaxBurstCatchUpSpeed)
        : System.Math.Clamp(excess * CatchUpGain, MinCatchUpSpeed, MaxCatchUpSpeed);

    private int ReadMore(Span<StereoSample> target, int filled)
    {
        lock (_bufferLock)
        {
            var buffer = _buffer;
            if (buffer == null)
                return filled;
            filled += buffer.Read(target.Slice(filled), ref _readPosition);
            PublishPlaybackIndex();
            return filled;
        }
    }

    private void EndUnderrun(Span<StereoSample> target, int filled)
    {
        target.Slice(filled).Clear();
        lock (_bufferLock)
        {
            _missedSamples += target.Length - filled;
            _buffering = true;
            _catchingUp = false;
            _aboveTargetSamples = 0;
            _skipOwed = 0.0;
        }
    }

    private void PublishPlaybackIndex() => System.Threading.Interlocked.Exchange(ref _playbackIndex, _readPosition);

    // AUDIO THREAD, no locks held. a receiver that can conceal a late frame puts it in the ring and returns the
    // sample count, mustnt wait on anything
    protected virtual int ConcealUnderrun() => 0;

    // CAPTURE THREAD, local owner's filtered mic samples
    public virtual void Write(ReadOnlySpan<StereoSample> samples) => PutSamples(samples);

    protected void PutSamples(ReadOnlySpan<StereoSample> samples) => PutAt(samples);

    // decoded or concealed receiver audio, caller keeps these calls from overlapping
    protected void PutDecoded(ReadOnlySpan<StereoSample> samples)
    {
        long first = PutAt(samples);
        if (first < 0)
            return;
        try
        {
            SamplesDecoded?.Invoke(this, samples, first);
        }
        catch
        {
        }
    }

    // ring global index of samples[0], -1 when nothing was written
    private long PutAt(ReadOnlySpan<StereoSample> samples)
    {
        if (samples.IsEmpty || IsDestroyed)
            return -1;

        float peak = 0f;
        for (int i = 0; i < samples.Length; i++)
        {
            float amplitude = samples[i].AbsoluteAmplitude;
            if (amplitude > peak)
                peak = amplitude;
        }
        _lastPeak = peak;

        lock (_bufferLock)
        {
            var buffer = EnsureBufferLocked();
            long first = buffer.GlobalIndex;
            buffer.Put(samples);
            _receivedData = true;
            return first;
        }
    }

    // DECODE THREAD, once per message with audio. wall clock on purpose cos it measures the network not the audio
    // lateness = arrival minus media time, relative to the runs earliest message
    // sender clock jumping past its audio ends the run so a pause never reads as one long late frame -xlinka
    protected void NoteArrival(double senderTime, long mediaStart)
    {
        double now = System.Diagnostics.Stopwatch.GetTimestamp() / (double)System.Diagnostics.Stopwatch.Frequency;
        double media = mediaStart / (double)_sampleRate;
        double senderLead = senderTime - media;

        var times = _arrivalTimes ??= new double[JitterHistory];
        var delays = _arrivalDelays ??= new double[JitterHistory];
        var runs = _arrivalRuns ??= new int[JitterHistory];
        var counted = _arrivalCounted ??= new bool[JitterHistory];
        var scratch = _jitterScratch ??= new double[JitterHistory];

        if (_arrivalCount > 0 && senderLead - _lastSenderLead > SenderPause)
            _arrivalRun++;
        _lastSenderLead = senderLead;

        // back-to-back decodes are one burst after a stall here or on the way, count it as one late event
        // the rest of the burst still sets how early a message can be
        bool burstTail = _arrivalCount > 0 && now - _lastArrival < SameBurst;
        _lastArrival = now;

        times[_arrivalHead] = now;
        delays[_arrivalHead] = now - media;
        runs[_arrivalHead] = _arrivalRun;
        counted[_arrivalHead] = !burstTail;
        _arrivalHead = _arrivalHead + 1 == JitterHistory ? 0 : _arrivalHead + 1;
        if (_arrivalCount < JitterHistory)
            _arrivalCount++;
        if (burstTail)
            return;

        double since = now - JitterWindow;
        int oldest = _arrivalHead - _arrivalCount;
        if (oldest < 0)
            oldest += JitterHistory;

        int n = 0;
        int runStart = 0;
        int run = int.MinValue;
        double earliest = 0.0;
        for (int k = 0; k < _arrivalCount; k++)
        {
            int i = oldest + k;
            if (i >= JitterHistory)
                i -= JitterHistory;
            if (times[i] < since)
                continue;
            if (runs[i] != run)
            {
                for (int j = runStart; j < n; j++)
                    scratch[j] -= earliest;
                run = runs[i];
                runStart = n;
                earliest = delays[i];
            }
            if (counted[i])
                scratch[n++] = delays[i];
            if (delays[i] < earliest)
                earliest = delays[i];
        }
        for (int j = runStart; j < n; j++)
            scratch[j] -= earliest;

        // too few recent samples, a target pushed high by an old stall falls back to the start value
        if (n < MinJitterSamples)
        {
            if (_targetDelaySeconds > InitialTargetDelay)
                _targetDelaySeconds = InitialTargetDelay;
            return;
        }

        Array.Sort(scratch, 0, n);
        double late = scratch[(int)(0.95 * (n - 1) + 0.5)];
        _targetDelaySeconds = (float)System.Math.Clamp(late + TargetMargin, MinTargetDelay, MaxTargetDelay);
    }

    // peak of the last batch written, capture thread for the owner, decoder for a receiver
    // plain volatile float so a level meter on the world thread reads it without the ring or a sync member -xlinka
    public float LastPeak => _lastPeak;

    protected long WriteHead
    {
        get
        {
            lock (_bufferLock)
                return _buffer?.GlobalIndex ?? 0L;
        }
    }

    // returns how many it got, caller checks there's a whole frame first
    protected int TakeSamples(Span<StereoSample> target, ref long globalPosition)
    {
        lock (_bufferLock)
        {
            var buffer = _buffer;
            if (buffer == null)
                return 0;
            return buffer.Read(target, ref globalPosition);
        }
    }

    protected long OldestAvailableSample
    {
        get
        {
            lock (_bufferLock)
                return _buffer?.StartGlobalIndex ?? 0L;
        }
    }

    // WORLD THREAD. UpdateManager.UpdateStreams from World.Update, a stream with no component still sizes its ring -xlinka
    public override void Update()
    {
        base.Update();
        int wanted = System.Math.Clamp(BufferSize.Value, MinBufferSize, MaxBufferSize);

        float delay = MinimumBufferDelay.Value;
        _minimumDelaySeconds = float.IsNaN(delay) || delay < 0f
            ? 0f
            : System.Math.Min(delay, MaxMinimumBufferDelay);

        if (_capacity != wanted || _buffer == null)
        {
            lock (_bufferLock)
            {
                _capacity = wanted;
                _buffer = new CircularAudioBuffer<StereoSample>(wanted, _buffer);
            }
        }

        OnWorldUpdate();
    }

    protected virtual void OnWorldUpdate()
    {
    }

    // for a voice going quiet on purpose so coming back doesnt play the rings leftovers first
    public void ResetBuffer()
    {
        lock (_bufferLock)
        {
            _buffer?.Clear();
            _readPosition = 0L;
            _buffering = true;
            _catchingUp = false;
            _aboveTargetSamples = 0;
            _skipOwed = 0.0;
            PublishPlaybackIndex();
        }
    }

    private CircularAudioBuffer<StereoSample> EnsureBufferLocked()
    {
        // no sync member read, this can run on the capture thread which only sees the mirrored capacity
        return _buffer ??= new CircularAudioBuffer<StereoSample>(_capacity <= 0 ? DefaultBufferSize : _capacity);
    }

    protected override void OnInit()
    {
        base.OnInit();
        BufferSize.Value = DefaultBufferSize;
        MinimumBufferDelay.Value = DefaultMinimumBufferDelay;
    }

    public override void Dispose()
    {
        lock (_bufferLock)
        {
            _buffer = null;
            _readPosition = 0L;
            _buffering = true;
            PublishPlaybackIndex();
        }
        SamplesDecoded = null;
        base.Dispose();
    }
}
