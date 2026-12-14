// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Threading;
using Lumora.Audio;

namespace Lumora.Core.Audio;

// world-thread writes and capture-thread reads may mix adjacent frames but float/bool members cannot tear - xlinka
public struct VoiceFilterSettings
{
    public bool Normalization;
    public bool NoiseSuppression;
    public float GateThreshold;
    public float GateAttack;
    public float GateHold;
    public float GateRelease;
    // speech level the leveller aims for, RMS dBFS
    public float TargetLevel;
    // fixed mic gain before the gate and leveller, dB
    public float MicrophoneGain;

    public static VoiceFilterSettings Default => new VoiceFilterSettings
    {
        Normalization = true,
        NoiseSuppression = true,
        GateThreshold = 0.02f,
        GateAttack = 0.01f,
        GateHold = 0.2f,
        GateRelease = 0.2f,
        TargetLevel = -18.5f,
        MicrophoneGain = 0f,
    };
}

// poll capture on main; SamplesCaptured only copies and wakes the chain
// suppression and events run on the chain thread using pushed settings without waiting for world updates - xlinka
public sealed class AudioInput : IDisposable
{
    // chain this far behind drops the oldest audio, the backlog never grows past it
    private const int MaxBacklogSeconds = 1;

    private const float HighPassHz = 80f;

    // THE LEVELLER. -xlinka
    private const float LevelSeconds = 1.5f;
    private const float LevelWindowDb = 20f;
    private const float MinLevellerGainDb = -12f;
    private const float MaxLevellerGainDb = 24f;
    private const float RiseDbPerSecond = 6f;
    private const float FallDbPerSecond = 20f;

    // a frame this quiet is not speech, overrides the VAD
    private const float LevelFloorDb = -70f;

    // voiced frames held out by the window this long = the mic got quieter for good, new device or capsule turned
    // away
    // so the next one is let in and the estimate follows
    private const float WindowEscapeSeconds = 2f;

    // RNNoise VAD at or above this = speech
    private const float VoiceThreshold = 0.5f;

    // THE ROOM
    // level going into the suppressor before mic gain. falls in a tenth of a second and rises 3 dB a second
    // so every gap between words pulls it down and speech barely lifts it. till 30 frames are in its just the
    // quietest frame seen -xlinka
    private const float FloorFallSeconds = 0.1f;
    private const float FloorRiseDbPerSecond = 3f;
    private const int FloorWarmupFrames = 30;
    // a muted or dropped device, not a room
    private const float FloorSilenceDb = -100f;

    // a 10 ms frame of steady noise peaks about 10 dB over its own RMS
    private const float LoudOverFloorDb = 16f;
    // the VAD flags voice in quiet hiss, but what the suppressor keeps of it sits about 30 dB under the room
    private const float VoiceOverFloorDb = -10f;
    // a voice this close to the room is a TV or the next room, not the microphone turned quieter
    private const float EscapeOverFloorDb = 20f;

    // a frame under the speech level only moves it within a second of one at or over it, so the speaker's soft
    // syllables still count and a TV or the next room on its own doesn't, even 10 dB under -xlinka
    private const float SpeakerSeconds = 1f;

    // seconds of speech before the leveller gain is saved for the device
    private const float SettleSeconds = 3f;
    private const float SettleToleranceDb = 1f;

    // before the gate, a quiet talker in a loud room reads as noise against the raw peak
    // costs 20 to 30 ms of latency, well under 1 ms of this thread per 10 ms frame -xlinka
    private readonly VoiceDenoiser _noiseSuppressor = new();

    // 5 ms lookahead = 5 ms more latency on every voice
    private readonly LimiterFilter _limiter = new(AudioSimulator.DefaultSampleRate, LimiterSettings.Default);

    private readonly IAudioDeviceInput _device;
    private readonly object _sync = new object();

    private AudioSamplesHandler? _raw;
    private AudioSamplesHandler? _filtered;
    private Action<AudioInput, StereoSample[], int>? _highPassed;
    private int _subscribers;
    private volatile bool _disposed;

    private StereoSample[] _resampled = Array.Empty<StereoSample>();
    private StereoSample[] _filterScratch = Array.Empty<StereoSample>();

    private double _resamplePosition;
    private StereoSample _resampleLast;

    private float _highPassLastInLeft;
    private float _highPassLastInRight;
    private float _highPassLastOutLeft;
    private float _highPassLastOutRight;

    private float _gateGain;
    private float _gateHoldRemaining;
    private bool _gateOpen;

    private float _levellerGainDb;
    // mean square of voiced speech post mic gain, 0 till a voiced frame
    private double _speechPower;
    private double _framePower;
    private int _frameFill;
    private bool _frameVoiced;
    private float _voicedSeconds;
    private float _windowHeldOut;
    private float _speakerRemaining;
    // mean square in dB before mic gain, unset till the first frame, see _floorFrames
    private float _noiseFloorDb;
    private int _floorFrames;
    private double _floorFramePower;
    private int _floorFrameFill;
    private volatile float _settledGainDb = float.NaN;
    private volatile float _voiceProbability;

    // written on the subscribing thread before the reset that reads it. NaN = new device
    private volatile float _gainSeedDb = float.NaN;
    private string? _seedDeviceId;

    private VoiceFilterSettings _settings = VoiceFilterSettings.Default;

    private readonly object _handoff = new object();
    private readonly AutoResetEvent _wake = new AutoResetEvent(false);
    private StereoSample[] _backlog = Array.Empty<StereoSample>();
    private int _backlogCount;
    private StereoSample[] _batch = Array.Empty<StereoSample>();
    private Thread? _chain;
    // reset the chain on its own thread at the next batch after a device restart - xlinka
    private volatile bool _resetPending;

    public AudioInput(IAudioDeviceInput device)
    {
        _device = device ?? throw new ArgumentNullException(nameof(device));
        _device.SamplesCaptured += OnSamplesCaptured;
    }

    public string Name => _device.Name;

    // devices own channel count, can be more than the stereo passed on, like an 8 input interface
    public int ChannelCount => (_device as IAudioChannelCapture)?.ChannelCount ?? 2;

    internal IAudioDeviceInput Device => _device;

    public string DeviceId => _device.DeviceId;

    public bool IsSystemDefault => _device.IsSystemDefault;

    public AudioEndpointKind? EndpointKind => (_device as IAudioEndpointInput)?.Kind;

    public AudioInputType InputType => _inputType ??= EndpointKind is AudioEndpointKind.OutputLoopback or AudioEndpointKind.SystemLoopback
        ? AudioInputType.Loopback
        : ClassifyCapture();
    private AudioInputType? _inputType;

    // a generic name like Built-in Audio Analog Stereo is still a mic when the platform flags it as hardware
    private AudioInputType ClassifyCapture()
    {
        var type = AudioInputTypes.Classify(_device.Name);
        return type == AudioInputType.Unknown && _device is IAudioEndpointDetail { IsPhysicalInput: true } ? AudioInputType.Capture : type;
    }

    // the output this input reads back, by the same name the output device setting holds. null when it isn't one or
    // it's unknown
    public string? ReadsBackOutput => (_device as IAudioEndpointDetail)?.ReadsBackOutput;

    public bool IsLoopback => AudioInputTypes.IsLoopback(InputType);

    // dead device stays registered so the list doesn't churn on headset sleep, it's not a default candidate
    public bool IsConnected => !_disposed && _device.SampleRate > 0;

    public bool IsCapturing => _device.IsCapturing;

    public bool IsActive => !_disposed && _device.IsCapturing && _subscribers > 0;

    // mixer rate, both events get resampled to it. set by the audio system at registration, 48 kHz simulator default till then
    public int TargetSampleRate { get; internal set; } = AudioSimulator.DefaultSampleRate;

    // a remove with no matching handler changes nothing
    // counting it anyway takes the count below zero and then the next subscriber leaves the bloody mic closed -xlinka
    public event AudioSamplesHandler NewRawSamples
    {
        add
        {
            if (value == null) return;
            lock (_sync)
            {
                _raw += value;
                _subscribers++;
                ApplyCaptureState();
            }
        }
        remove
        {
            if (value == null) return;
            lock (_sync)
            {
                var before = _raw;
                _raw -= value;
                if (ReferenceEquals(before, _raw))
                    return;
                _subscribers--;
                ApplyCaptureState();
            }
        }
    }

    public event AudioSamplesHandler NewFilteredSamples
    {
        add
        {
            if (value == null) return;
            lock (_sync)
            {
                _filtered += value;
                _subscribers++;
                ApplyCaptureState();
            }
        }
        remove
        {
            if (value == null) return;
            lock (_sync)
            {
                var before = _filtered;
                _filtered -= value;
                if (ReferenceEquals(before, _filtered))
                    return;
                _subscribers--;
                ApplyCaptureState();
            }
        }
    }

    // past the high pass, before the suppressor, on the chain thread, (input, buffer, count)
    // buffer is the chains scratch, read it during the call and leave it be. a subscriber keeps the whole chain
    // running -xlinka
    public event Action<AudioInput, StereoSample[], int>? HighPassedSamples
    {
        add
        {
            if (value == null) return;
            lock (_sync)
            {
                _highPassed += value;
                _subscribers++;
                ApplyCaptureState();
            }
        }
        remove
        {
            if (value == null) return;
            lock (_sync)
            {
                var before = _highPassed;
                _highPassed -= value;
                if (ReferenceEquals(before, _highPassed))
                    return;
                _subscribers--;
                ApplyCaptureState();
            }
        }
    }

    // latest RNNoise VAD, 0 noise to 1 voice. suppression off = no VAD, 1 while the gate is open, 0 shut
    // 0 while the device is closed
    public float VoiceProbability => _voiceProbability;

    // world thread
    public static bool IsVoiceCaptureAllowed(User? user, World? world)
        => user != null && world != null && world.IsFocused
           && !EngineSettings.MicrophoneMuted && !user.IsMuted.Value && !user.IsSilenced.Value;

    // allowed and the talk control down if push to talk wants it. the device stays open either way
    public static bool IsVoiceSending(User? user, World? world)
        => IsVoiceCaptureAllowed(user, world) && MicTalk.Sending;

    // balanced calls only or a stray release closes the device right under a live voice stream -xlinka
    public void AddSubscriber()
    {
        if (_disposed)
            return;
        lock (_sync)
        {
            _subscribers++;
            ApplyCaptureState();
        }
    }

    public void RemoveSubscriber()
    {
        if (_disposed)
            return;
        lock (_sync)
        {
            if (_subscribers <= 0)
                return;
            _subscribers--;
            ApplyCaptureState();
        }
    }

    public void ApplySettings(in VoiceFilterSettings settings)
    {
        _settings.Normalization = settings.Normalization;
        _settings.NoiseSuppression = settings.NoiseSuppression;
        _settings.GateThreshold = Sanitize(settings.GateThreshold, 0f, 1f, 0.02f);
        _settings.GateAttack = Sanitize(settings.GateAttack, 0.001f, 1f, 0.01f);
        _settings.GateHold = Sanitize(settings.GateHold, 0f, 5f, 0.2f);
        _settings.GateRelease = Sanitize(settings.GateRelease, 0.001f, 5f, 0.2f);
        _settings.TargetLevel = Sanitize(settings.TargetLevel, SettingsCatalog.VoiceTargetLevel.Min, SettingsCatalog.VoiceTargetLevel.Max, -18.5f);
        _settings.MicrophoneGain = Sanitize(settings.MicrophoneGain, SettingsCatalog.MicrophoneGain.Min, SettingsCatalog.MicrophoneGain.Max, 0f);
    }

    // PLATFORM THREAD

    private void OnSamplesCaptured(ReadOnlySpan<StereoSample> samples)
    {
        if (_disposed || samples.IsEmpty)
            return;

        try
        {
            lock (_handoff)
            {
                int cap = MaxBacklogSeconds * System.Math.Max(_device.SampleRate, 8000);
                if (samples.Length >= cap)
                {
                    samples = samples.Slice(samples.Length - cap);
                    _backlogCount = 0;
                }
                else if (_backlogCount + samples.Length > cap)
                {
                    int drop = _backlogCount + samples.Length - cap;
                    Array.Copy(_backlog, drop, _backlog, 0, _backlogCount - drop);
                    _backlogCount -= drop;
                }

                if (_backlog.Length < _backlogCount + samples.Length)
                    Array.Resize(ref _backlog, GrownSize(_backlog.Length, _backlogCount + samples.Length));
                samples.CopyTo(_backlog.AsSpan(_backlogCount));
                _backlogCount += samples.Length;

                if (_chain == null)
                {
                    _chain = new Thread(RunChain) { IsBackground = true, Name = "Lumora Voice Chain" };
                    _chain.Start();
                }
            }
            _wake.Set();
        }
        catch
        {
            // a throw here goes into the platform capture callback and kills the fucking device
        }
    }

    // CHAIN THREAD

    private void RunChain()
    {
        while (!_disposed)
        {
            _wake.WaitOne(250);

            int count;
            lock (_handoff)
            {
                count = _backlogCount;
                if (count > 0)
                {
                    if (_batch.Length < count)
                        _batch = new StereoSample[GrownSize(_batch.Length, count)];
                    Array.Copy(_backlog, _batch, count);
                    _backlogCount = 0;
                }
            }

            if (_resetPending)
            {
                _resetPending = false;
                ResetFilterState();
            }

            if (count > 0 && !_disposed)
                Process(_batch.AsSpan(0, count));
        }
    }

    private void Process(ReadOnlySpan<StereoSample> samples)
    {
        try
        {
            int deviceRate = _device.SampleRate;
            int targetRate = TargetSampleRate;

            ReadOnlySpan<StereoSample> atTargetRate;
            if (deviceRate > 0 && targetRate > 0 && deviceRate != targetRate)
            {
                int produced = Resample(samples, (double)deviceRate / targetRate);
                atTargetRate = _resampled.AsSpan(0, produced);
            }
            else
            {
                atTargetRate = samples;
            }

            if (atTargetRate.IsEmpty)
                return;

            _raw?.Invoke(atTargetRate);

            int rate = targetRate > 0 ? targetRate : AudioSimulator.DefaultSampleRate;
            EnsureCapacity(ref _filterScratch, atTargetRate.Length);
            var work = _filterScratch.AsSpan(0, atTargetRate.Length);
            atTargetRate.CopyTo(work);

            HighPass(work, rate);

            var filtered = _filtered;
            var highPassed = _highPassed;
            if (filtered == null && highPassed == null)
            {
                LastPeak = Peak(work) * DbToGain(_settings.MicrophoneGain);
                _voiceProbability = 0f;
                return;
            }

            if (highPassed != null)
            {
                try
                {
                    highPassed.Invoke(this, _filterScratch, work.Length);
                }
                catch
                {
                    // a throwing tap loses its own block, not the voice
                }
            }

            // suppressor buffers, output length != input length, the rest of the chain runs on what it produced
            int filteredLength = Filter(work, rate);
            if (filteredLength > 0)
                filtered?.Invoke(work.Slice(0, filteredLength));
        }
        catch
        {
            // a throw here kills the chain thread for good, a bad frame gets dropped
        }
    }

    // linear. fractional cursor and previous sample carry across calls so buffers interpolate across the seam, not
    // from zero
    // rate = source samples per output sample
    private int Resample(ReadOnlySpan<StereoSample> source, double rate)
    {
        if (!(rate > 0.0) || double.IsInfinity(rate))
            rate = 1.0;

        double position = _resamplePosition;
        if (!(position >= -1.0))
            position = -1.0;

        int last = source.Length - 1;
        int capacity = (int)((source.Length - position) / rate) + 2;
        EnsureCapacity(ref _resampled, capacity);

        int produced = 0;
        var target = _resampled;
        while (position <= last && produced < target.Length)
        {
            int index = (int)System.Math.Floor(position);
            float fraction = (float)(position - index);
            StereoSample a = index < 0 ? _resampleLast : source[index];
            StereoSample b = index < last ? source[index + 1] : a;
            target[produced++] = a.LerpTo(b, fraction);
            position += rate;
        }

        _resampleLast = source[last];
        // rebase onto the next call's span, cursor lands in (-1, rate - 1]
        _resamplePosition = position - source.Length;
        return produced;
    }

    // last frame's peak after mic gain, before the gate, for level meters
    // written on the audio thread, read anywhere, one float can't tear
    public float LastPeak { get; private set; }

    // returns valid samples out, not always the count in, the suppressor works in whole 10 ms frames and lags
    // high pass already ran
    private int Filter(Span<StereoSample> buffer, int sampleRate)
    {
        // gate and leveller step in 10 ms frames, with the suppressor on those are its frames, each with its VAD
        int frameSize = System.Math.Max(1, sampleRate / 100);
        TrackFloor(buffer, sampleRate, frameSize);

        bool voiceActivity = false;
        if (_settings.NoiseSuppression)
        {
            int produced = _noiseSuppressor.Process(buffer, sampleRate);
            if (produced <= 0)
            {
                // still filling the first window, the meter shouldn't flatline meanwhile
                LastPeak = 0f;
                return 0;
            }
            buffer = buffer.Slice(0, produced);
            voiceActivity = _noiseSuppressor.OutputRunCount > 0;
        }

        float trim = DbToGain(_settings.MicrophoneGain);
        LastPeak = Peak(buffer) * trim;

        int runs = voiceActivity ? _noiseSuppressor.OutputRunCount : 0;
        int run = 0;
        int at = 0;
        while (at < buffer.Length)
        {
            int length;
            float voice;
            if (run < runs)
            {
                length = _noiseSuppressor.OutputRunLength(run);
                voice = _noiseSuppressor.OutputRunVoiceProbability(run);
                run++;
            }
            else
            {
                length = System.Math.Max(1, frameSize - _frameFill);
                voice = -1f;
            }
            length = System.Math.Min(length, buffer.Length - at);
            Level(buffer.Slice(at, length), sampleRate, frameSize, trim, voice);
            at += length;
        }

        _voiceProbability = voiceActivity ? _noiseSuppressor.VoiceProbability : (_gateOpen ? 1f : 0f);
        _limiter.Process(buffer, sampleRate);
        return buffer.Length;
    }

    // one frame, or what a call boundary left of one, through gate and leveller
    // voice = that frames VAD, negative when none was measured
    private void Level(Span<StereoSample> segment, int sampleRate, int frameSize, float trim, float voice)
    {
        float seconds = segment.Length / (float)sampleRate;

        double power = 0.0;
        float peak = 0f;
        for (int i = 0; i < segment.Length; i++)
        {
            float left = segment[i].left * trim;
            float right = segment[i].right * trim;
            power += (left * left + right * right) * 0.5;
            float amplitude = MathF.Max(MathF.Abs(left), MathF.Abs(right));
            if (amplitude > peak)
                peak = amplitude;
        }

        // open on VAD or post-gain peak only when it also clears the room floor
        // gain alone must not hold the gate open or the leveller learns amplified room noise as speech - xlinka
        bool roomKnown = _floorFrames > 0;
        float roomDb = _noiseFloorDb + _settings.MicrophoneGain;
        bool voiced = voice >= VoiceThreshold
                      && (!roomKnown || PowerToDb(power / segment.Length) >= roomDb + VoiceOverFloorDb);
        bool loud = _settings.GateThreshold <= 0f
                    || (peak * DbToGain(_levellerGainDb) >= _settings.GateThreshold
                        && (!roomKnown || GainToDb(peak) >= roomDb + LoudOverFloorDb));
        if (voiced || loud)
            _gateHoldRemaining = _settings.GateHold;
        else
            _gateHoldRemaining -= seconds;
        bool open = voiced || loud || _gateHoldRemaining > 0f;
        _gateOpen = open;

        // counts toward the speech level when the VAD calls it voice, or when it's loud with no VAD
        // gate open alone isn't enough, the hold after every word is just the room
        _framePower += power;
        _frameFill += segment.Length;
        if (voice >= 0f ? voiced : loud)
            _frameVoiced = true;
        if (_frameFill >= frameSize)
        {
            float frameSeconds = _frameFill / (float)sampleRate;
            if (_speakerRemaining > 0f)
                _speakerRemaining -= frameSeconds;
            if (_frameVoiced)
                MeasureSpeech(_framePower / _frameFill, frameSeconds);
            _framePower = 0.0;
            _frameFill = 0;
            _frameVoiced = false;
        }

        float from = _levellerGainDb;
        float to = from;
        if (!_settings.Normalization)
        {
            to = 0f;
        }
        else if (open && _speechPower > 0.0)
        {
            float want = System.Math.Clamp(_settings.TargetLevel - PowerToDb(_speechPower), MinLevellerGainDb, MaxLevellerGainDb);
            to = want > from
                ? MathF.Min(want, from + RiseDbPerSecond * seconds)
                : MathF.Max(want, from - FallDbPerSecond * seconds);
            if (_voicedSeconds >= SettleSeconds && MathF.Abs(want - to) <= SettleToleranceDb)
                _settledGainDb = to;
        }
        _levellerGainDb = to;

        float gateTarget = open ? 1f : 0f;
        float rampSeconds = open ? _settings.GateAttack : _settings.GateRelease;
        float gateStep = rampSeconds <= 0f ? 1f : 1f / (rampSeconds * sampleRate);
        float gainFrom = trim * DbToGain(from);
        float gainTo = trim * DbToGain(to);
        float inverseLength = 1f / segment.Length;
        for (int i = 0; i < segment.Length; i++)
        {
            if (_gateGain < gateTarget)
            {
                _gateGain += gateStep;
                if (_gateGain > gateTarget) _gateGain = gateTarget;
            }
            else if (_gateGain > gateTarget)
            {
                _gateGain -= gateStep;
                if (_gateGain < gateTarget) _gateGain = gateTarget;
            }

            float gain = gainFrom + (gainTo - gainFrom) * (i * inverseLength);
            segment[i] = segment[i].Multiply(_gateGain * gain);
        }
    }

    private void MeasureSpeech(double meanSquare, float seconds)
    {
        if (!(meanSquare > 0.0) || PowerToDb(meanSquare) < LevelFloorDb)
            return;

        // nothing is learned before the room is
        if (_floorFrames < FloorWarmupFrames)
            return;
        // and a frame no louder than the room is not a voice level
        float levelDb = PowerToDb(meanSquare);
        float roomDb = _noiseFloorDb + _settings.MicrophoneGain;
        if (levelDb < roomDb)
            return;

        float speechDb = _speechPower > 0.0 ? PowerToDb(_speechPower) : levelDb;
        if (levelDb >= speechDb)
            _speakerRemaining = SpeakerSeconds;

        if (_speechPower <= 0.0)
        {
            _speechPower = meanSquare;
        }
        else if (levelDb < speechDb - LevelWindowDb || _speakerRemaining <= 0f)
        {
            if (levelDb < roomDb + EscapeOverFloorDb)
                return;
            _windowHeldOut += seconds;
            if (_windowHeldOut < WindowEscapeSeconds)
                return;
            _speechPower = meanSquare;
        }
        else
        {
            _speechPower += (meanSquare - _speechPower) * System.Math.Min(1.0, seconds / LevelSeconds);
        }

        _windowHeldOut = 0f;
        _voicedSeconds += seconds;
    }

    private void TrackFloor(ReadOnlySpan<StereoSample> buffer, int sampleRate, int frameSize)
    {
        for (int i = 0; i < buffer.Length; i++)
        {
            var sample = buffer[i];
            _floorFramePower += (sample.left * sample.left + sample.right * sample.right) * 0.5;
            if (++_floorFrameFill < frameSize)
                continue;

            double meanSquare = _floorFramePower / _floorFrameFill;
            float seconds = _floorFrameFill / (float)sampleRate;
            _floorFramePower = 0.0;
            _floorFrameFill = 0;
            if (!(meanSquare > 0.0))
                continue;
            float db = PowerToDb(meanSquare);
            if (db < FloorSilenceDb)
                continue;

            if (_floorFrames == 0 || (_floorFrames < FloorWarmupFrames && db < _noiseFloorDb))
                _noiseFloorDb = db;
            else if (db < _noiseFloorDb)
                _noiseFloorDb += (db - _noiseFloorDb) * MathF.Min(1f, seconds / FloorFallSeconds);
            else if (_floorFrames >= FloorWarmupFrames)
                _noiseFloorDb = MathF.Min(db, _noiseFloorDb + FloorRiseDbPerSecond * seconds);
            if (_floorFrames < FloorWarmupFrames)
                _floorFrames++;
        }
    }

    private static float DbToGain(float db) => MathF.Pow(10f, db / 20f);

    private static float GainToDb(float gain) => 20f * MathF.Log10(gain);

    private static float PowerToDb(double power) => 10f * (float)System.Math.Log10(power);

    private static double DbToPower(float db) => System.Math.Pow(10.0, db / 10.0);

    private static float Peak(ReadOnlySpan<StereoSample> buffer)
    {
        float peak = 0f;
        for (int i = 0; i < buffer.Length; i++)
        {
            float amplitude = buffer[i].AbsoluteAmplitude;
            if (amplitude > peak)
                peak = amplitude;
        }
        return peak;
    }

    // one pole, two multiplies a sample. strips rumble, desk thumps and the DC offset of cheap capsules, leaves the
    // voice band alone
    private void HighPass(Span<StereoSample> buffer, int sampleRate)
    {
        float rc = 1f / (2f * MathF.PI * HighPassHz);
        float dt = 1f / sampleRate;
        float alpha = rc / (rc + dt);

        for (int i = 0; i < buffer.Length; i++)
        {
            var sample = buffer[i];

            float outLeft = alpha * (_highPassLastOutLeft + sample.left - _highPassLastInLeft);
            float outRight = alpha * (_highPassLastOutRight + sample.right - _highPassLastInRight);

            _highPassLastInLeft = sample.left;
            _highPassLastInRight = sample.right;
            _highPassLastOutLeft = outLeft;
            _highPassLastOutRight = outRight;

            buffer[i] = new StereoSample(outLeft, outRight);
        }
    }

    private void ApplyCaptureState()
    {
        if (_disposed)
            return;

        try
        {
            if (_subscribers > 0)
            {
                if (!_device.IsCapturing)
                {
                    lock (_handoff)
                        _backlogCount = 0;
                    _seedDeviceId = DeviceId;
                    _gainSeedDb = EngineSettings.MicrophoneGainSeed(_seedDeviceId);
                    _settledGainDb = float.NaN;
                    _resetPending = true;
                    _device.Start();
                }
            }
            else if (_device.IsCapturing)
            {
                _device.Stop();
                // or the last frame before close stays on every meter reading this -xlinka
                LastPeak = 0f;
                _voiceProbability = 0f;
                KeepGainSeed();
            }
        }
        catch (Exception ex)
        {
            Logging.Logger.Warn($"AudioInput: '{Name}' refused a capture state change: {ex.Message}");
        }
    }

    // settled leveller gain is saved under the device it was opened on
    // a device switched mid capture gets no seed from this run, the gain may still be the old device's
    private void KeepGainSeed()
    {
        float settled = _settledGainDb;
        string? device = _seedDeviceId;
        if (!float.IsFinite(settled) || string.IsNullOrEmpty(device) || !string.Equals(device, DeviceId, StringComparison.Ordinal))
            return;
        EngineSettings.SetMicrophoneGainSeed(device, settled);
    }

    private void ResetFilterState()
    {
        _resamplePosition = 0.0;
        _resampleLast = default;
        _highPassLastInLeft = 0f;
        _highPassLastInRight = 0f;
        _highPassLastOutLeft = 0f;
        _highPassLastOutRight = 0f;
        _gateGain = 0f;
        _gateHoldRemaining = 0f;
        _gateOpen = false;

        float seed = _gainSeedDb;
        bool seeded = float.IsFinite(seed);
        _levellerGainDb = seeded ? System.Math.Clamp(seed, MinLevellerGainDb, MaxLevellerGainDb) : 0f;
        _speechPower = seeded ? DbToPower(_settings.TargetLevel - _levellerGainDb) : 0.0;
        _framePower = 0.0;
        _frameFill = 0;
        _frameVoiced = false;
        _voicedSeconds = 0f;
        _windowHeldOut = 0f;
        _speakerRemaining = 0f;
        _noiseFloorDb = 0f;
        _floorFrames = 0;
        _floorFramePower = 0.0;
        _floorFrameFill = 0;
        _settledGainDb = float.NaN;
        _voiceProbability = 0f;
        _limiter.Reset();
        // new device, the nets recurrent state carries the old devices noise over and suppresses the wrong noise till
        // it re-learns
        // sounds like the new mic is fucked
        _noiseSuppressor.Reset();
    }

    private static void EnsureCapacity(ref StereoSample[] buffer, int length)
    {
        if (buffer.Length >= length)
            return;
        buffer = new StereoSample[GrownSize(buffer.Length, length)];
    }

    // grow in steps, not to the exact size, so a frame that wobbles by a sample doesn't allocate every time
    private static int GrownSize(int current, int length)
    {
        int size = current == 0 ? 1024 : current;
        while (size < length)
            size *= 2;
        return size;
    }

    private static float Sanitize(float value, float min, float max, float fallback)
    {
        if (float.IsNaN(value) || float.IsInfinity(value))
            return fallback;
        return value < min ? min : (value > max ? max : value);
    }

    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;

        lock (_sync)
        {
            _raw = null;
            _filtered = null;
            _highPassed = null;
            _subscribers = 0;
        }

        try
        {
            _device.SamplesCaptured -= OnSamplesCaptured;
            if (_device.IsCapturing)
            {
                _device.Stop();
                KeepGainSeed();
            }
        }
        catch
        {
            // shutdown, a device that won't close cleanly isn't worth a throw
        }

        _wake.Set();
        Thread? chain;
        lock (_handoff)
            chain = _chain;
        // dispose the event only once the thread is out of its wait, or the wait throws on a dead handle
        if (chain == null || chain.Join(500))
            _wake.Dispose();
    }
}
