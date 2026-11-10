// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Lumora.Audio;
using Lumora.Core.Assets;
using Lumora.Core.Media;

namespace Lumora.Core.Components.Audio;

// Cue state and transport are local. Position uses the local clock since cue start.
// The world thread copies fields under a lock; the audio thread never accesses sync members.
[ComponentCategory("Audio")]
public sealed class AudioCuePlayer : Component, IWorldAudioDataSource, IPlayable
{
    public readonly AssetRef<AudioClip> Clip;

    public readonly SyncAssetList<AudioClip> Clips;

    [Range(0f, 1f, "0.00")]
    public readonly Sync<float> Volume;

    // playback rate, 2 = an octave up and twice as fast
    [Range(0.05f, 4f, "0.00")]
    public readonly Sync<float> Pitch;

    public readonly Sync<bool> Loop;

    // plays from the top on enable or slot activation
    public readonly Sync<bool> PlayOnEnable;

    // fade frames at start and stop so neither clicks
    private const int EdgeFrames = 96;

    // a cue still waiting on its clip after this many seconds is dropped, not played late
    private const double CueWaitSeconds = 1.5;

    // a streamed clip's tap is a decoder and an open file, kept while a cue plays and this many seconds after
    private const double TapIdleSeconds = 30.0;

    private readonly object _lock = new();

    // audio-thread snapshot, written under the lock once per world frame
    private AudioClipData? _data;
    private ClipTap? _tap;
    private bool _loop;
    private float _gain;
    private double _rate;
    private int _generation;
    private bool _playing;
    private double _from;

    // audio thread only
    private int _heardGeneration = -1;
    private double _cursor;
    private int _fadeIn;
    private int _fadeOut;
    private bool _wasPlaying;
    private AudioClipData? _lastData;
    private ClipTap? _lastTap;
    private ClipInterpolator<StereoSample>? _stereoReader;
    private ClipInterpolator<WideSample>? _wideReader;

    // audio thread sets this when a non-looping clip runs out
    private volatile int _finishedGeneration = -1;
    private volatile bool _isActive;

    // the clip's channels for the mixer, written by the world frame and read before every pull
    private volatile int _channels = 2;
    private volatile uint _channelMask;

    // world thread
    private ulong _lastUpdate;
    private bool _cued;
    private int _cueGeneration;
    private double _cueAt;
    private double _cueRequested;
    private bool _started;
    private double _cueFrom;
    private double _startedAt;
    private double _heldAt = double.NaN;
    private int _lastPick = -1;
    private double _lastCued = double.NegativeInfinity;
    private int _nextInOrder;
    private readonly Random _random = new();

    public AudioCuePlayer()
    {
        Clip = new AssetRef<AudioClip>(this);
        Clips = new SyncAssetList<AudioClip>(this);
        Volume = new Sync<float>(this, 1f);
        Pitch = new Sync<float>(this, 1f);
        Loop = new Sync<bool>(this, false);
        PlayOnEnable = new Sync<bool>(this, true);
    }

    // THIS MACHINE'S CUE

    // clip for the next cue, null = Clip
    public IAssetProvider<AudioClip>? CueClip { get; set; }

    // multiplies Volume for the next cues
    public float CueVolume { get; set; } = 1f;

    // multiplies Pitch for the next cues
    public float CuePitch { get; set; } = 1f;

    // null = follow Loop
    public bool? CueLoop { get; set; }

    // playing here or waiting to start
    public bool IsCuePlaying => _cued && _finishedGeneration != _cueGeneration;

    public IAssetProvider<AudioClip>? CurrentClip => CueClip ?? Clip.Target;

    // from the top after delay seconds, a disabled player plays nothing
    public void Cue(float delay = 0f)
    {
        _heldAt = double.NaN;
        CueFrom(delay, 0.0);
    }

    private void CueFrom(float delay, double from)
    {
        var world = World;
        if (world == null || IsDestroyed || !Enabled.Value || Slot?.IsActive != true)
            return;
        double now = world.Time.TotalTime;
        _cued = true;
        _started = false;
        _cueGeneration++;
        _cueRequested = now;
        _cueAt = now + (float.IsFinite(delay) && delay > 0f ? delay : 0f);
        _cueFrom = double.IsFinite(from) && from > 0.0 ? from : 0.0;
        Push();
    }

    public void Cue(IAssetProvider<AudioClip>? clip, float volume = 1f, float pitch = 1f, bool? loop = null, float delay = 0f)
    {
        CueClip = clip;
        CueVolume = volume;
        CuePitch = pitch;
        CueLoop = loop;
        Cue(delay);
    }

    public void StopCue()
    {
        if (!_cued)
            return;
        _cued = false;
        _started = false;
        Push();
    }

    // TRANSPORT
    // seconds into the clip by this machine's world clock, the mixer's cursor belongs to the audio thread alone

    private double Rate
    {
        get
        {
            double rate = Sanitize(Pitch.Value) * Sanitize(CuePitch);
            return rate < 0.01 ? 0.01 : rate;
        }
    }

    private bool LoopsNow => CueLoop ?? Loop.Value;

    public double ClipLength
    {
        get
        {
            var provider = CurrentClip;
            double length = provider is { IsDestroyed: false } ? provider.Asset?.Duration ?? 0.0 : 0.0;
            return length > 0.0 ? length : -1.0;
        }
    }

    public bool IsStreaming => false;

    public bool IsPlaying => IsCuePlaying;

    public bool IsFinished => _cueGeneration > 0 && _finishedGeneration == _cueGeneration;

    public float Position
    {
        get
        {
            if (!double.IsNaN(_heldAt))
                return (float)_heldAt;
            if (!_cued)
                return 0f;
            double length = ClipLength;
            if (IsFinished)
                return length > 0.0 ? (float)length : 0f;
            if (!_started)
                return (float)_cueFrom;
            double at = _cueFrom + ((World?.Time.TotalTime ?? _startedAt) - _startedAt) * Rate;
            if (length > 0.0)
                at = LoopsNow ? at % length : System.Math.Min(at, length);
            return (float)at;
        }
        set
        {
            double at = float.IsFinite(value) && value > 0f ? value : 0.0;
            if (IsCuePlaying)
                CueFrom(0f, at);
            else
                _heldAt = at;
        }
    }

    public float NormalizedPosition
    {
        get
        {
            double length = ClipLength;
            return length > 0.0 ? (float)(Position / length) : -1f;
        }
        set
        {
            double length = ClipLength;
            if (length > 0.0 && float.IsFinite(value))
                Position = (float)(value * length);
        }
    }

    // a multiple on top of Pitch, local like the rest of the cue
    public float Speed
    {
        get => (float)Rate;
        set
        {
            if (!float.IsFinite(value))
                return;
            if (IsCuePlaying && _started)
            {
                _cueFrom = Position;
                _startedAt = World?.Time.TotalTime ?? _startedAt;
            }
            float pitch = Sanitize(Pitch.Value);
            CuePitch = pitch > 0f ? value / pitch : value;
        }
    }

    bool IPlayable.Loop
    {
        get => LoopsNow;
        set => CueLoop = value;
    }

    public void Play() => Cue();

    public void Stop()
    {
        _heldAt = double.NaN;
        StopCue();
    }

    public void Pause()
    {
        if (!IsCuePlaying)
            return;
        _heldAt = Position;
        StopCue();
    }

    public void Resume()
    {
        if (IsCuePlaying)
            return;
        double from = double.IsNaN(_heldAt) ? 0.0 : _heldAt;
        _heldAt = double.NaN;
        CueFrom(0f, from);
    }

    // picks from Clips, or Clip if empty, by order. index only for ByIndex. local choice
    public IAssetProvider<AudioClip>? PickClip(AudioCueOrder order, int index = 0)
    {
        int count = Clips.Count;
        if (count == 0)
            return Clip.Target;
        int pick = order switch
        {
            AudioCueOrder.InOrder => _nextInOrder++ % count,
            AudioCueOrder.ByIndex => ((index % count) + count) % count,
            AudioCueOrder.RandomNoRepeat when count > 1 && _lastPick >= 0 && _lastPick < count
                => (_lastPick + 1 + _random.Next(count - 1)) % count,
            _ => _random.Next(count),
        };
        if (_nextInOrder >= count)
            _nextInOrder = 0;
        _lastPick = pick;
        return Clips.GetElement(pick).Target;
    }

    // WORLD FRAME

    public override void OnCommonUpdate()
    {
        base.OnCommonUpdate();
        var world = World;
        if (world == null)
            return;

        // updates stop while disabled or the slot is inactive, so a gap in UpdateIndex means it just came back on
        ulong now = world.Time.UpdateIndex;
        bool cameOn = _lastUpdate == 0 || now > _lastUpdate + 1;
        _lastUpdate = now;
        if (cameOn && PlayOnEnable.Value)
            Cue();

        Push();
    }

    public override void OnDisabled()
    {
        base.OnDisabled();
        Silence();
    }

    public override void OnStart()
    {
        base.OnStart();
        if (Slot != null)
            Slot.OnActiveChanged += HandleActiveChanged;
    }

    public override void OnDestroy()
    {
        if (Slot != null)
            Slot.OnActiveChanged -= HandleActiveChanged;
        Silence();
        lock (_lock)
        {
            _data = null;
            _tap?.Dispose();
            _tap = null;
        }
        base.OnDestroy();
    }

    // an inactive slot stops its updates at once, without this the sound rings on
    private void HandleActiveChanged(Slot slot, bool active)
    {
        if (!active || !(Slot?.IsActive ?? false))
            Silence();
    }

    private void Silence()
    {
        _cued = false;
        _started = false;
        _lastUpdate = 0;
        lock (_lock)
        {
            _playing = false;
            // updates stop while switched off, so the idle timer would never let go of a streamed tap
            if (_tap is { IsStreamed: true })
            {
                _tap.Dispose();
                _tap = null;
            }
        }
        _lastCued = double.NegativeInfinity;
    }

    private void Push()
    {
        var world = World;
        var provider = CurrentClip;
        var asset = provider is { IsDestroyed: false } ? provider.Asset : null;
        var data = asset != null && asset.IsReady ? asset.Data : null;
        double time = world?.Time.TotalTime ?? 0.0;
        bool background = world != null && world.Focus == Lumora.Core.World.WorldFocus.Background;

        if (_cued && !_started)
        {
            if (time - _cueRequested > CueWaitSeconds + System.Math.Max(0.0, _cueAt - _cueRequested))
                _cued = false;
            else if (time >= _cueAt && data != null)
            {
                _started = true;
                _startedAt = time;
            }
        }

        bool playing = _cued && _started && data != null && !background && Enabled.Value
                       && _finishedGeneration != _cueGeneration;
        float gain = Sanitize(Volume.Value) * Sanitize(CueVolume);
        double rate = Sanitize(Pitch.Value) * Sanitize(CuePitch);
        if (rate < 0.01)
            rate = 0.01;
        // a cue that ran out stays cued until stopped, and that is not a reason to keep a file open
        if (_cued && _finishedGeneration != _cueGeneration)
            _lastCued = time;
        bool keepTap = data != null && (!data.IsStreamed || time - _lastCued < TapIdleSeconds);

        lock (_lock)
        {
            if (!ReferenceEquals(_data, data) || !keepTap)
            {
                _tap?.Dispose();
                _tap = null;
            }
            if (keepTap && _tap == null)
                _tap = data!.OpenTap();
            _data = data;
            _loop = CueLoop ?? Loop.Value;
            _gain = gain;
            _rate = rate;
            _generation = _cueGeneration;
            _playing = playing;
            _from = _cueFrom;
        }
        _isActive = playing || _wasPlaying;
        // a fade out still reads the old clip, so only update the count when there's a clip
        if (data != null)
        {
            _channels = data.PlayedChannels;
            _channelMask = data.ChannelMask;
        }
    }

    private static float Sanitize(float value) => float.IsFinite(value) && value > 0f ? value : 0f;

    // AUDIO THREAD

    public int ChannelCount => _channels;

    public uint ChannelMask => _channelMask;

    public bool IsActive => _isActive;

    public void Read(Span<StereoSample> buffer, AudioSimulator simulator) => ReadFrames(buffer, simulator);

    // a clip of more than two channels, every one of them
    public void Read(Span<WideSample> buffer, AudioSimulator simulator) => ReadFrames(buffer, simulator);

    private ClipInterpolator<S> Reader<S>() where S : unmanaged, IAudioSample<S>
        => typeof(S) == typeof(StereoSample)
            ? (ClipInterpolator<S>)(object)(_stereoReader ??= new ClipInterpolator<StereoSample>())
            : (ClipInterpolator<S>)(object)(_wideReader ??= new ClipInterpolator<WideSample>());

    // one body for stereo and wide frames, same steps on the same numbers, only the frame type differs
    private void ReadFrames<S>(Span<S> buffer, AudioSimulator simulator) where S : unmanaged, IAudioSample<S>
    {
        AudioClipData? data;
        ClipTap? tap;
        bool loop, playing;
        float gain;
        double rate;
        int generation;
        double from;
        lock (_lock)
        {
            data = _data;
            tap = _tap;
            loop = _loop;
            gain = _gain;
            rate = _rate;
            generation = _generation;
            from = _from;
            // a stalled world thread leaves the last snapshot playing, stops come from the world side and never from a
            // timeout
            playing = _playing;
        }

        if (generation != _heardGeneration && playing)
        {
            _heardGeneration = generation;
            _cursor = data != null ? from * data.SampleRate : 0.0;
            _fadeIn = EdgeFrames;
            _fadeOut = 0;
        }

        if (!playing && _wasPlaying)
        {
            // fade out what was playing, don't cut it mid-wave
            _fadeOut = EdgeFrames;
            _wasPlaying = false;
            data = _lastData;
            tap = _lastTap;
        }
        else if (playing)
        {
            _wasPlaying = true;
            _lastData = data;
            _lastTap = tap;
        }

        if (data == null || tap == null || data.FrameCount == 0 || (!playing && _fadeOut <= 0))
        {
            buffer.Clear();
            _isActive = playing;
            return;
        }

        int frames = data.FrameCount;
        double step = rate * data.SampleRate / simulator.SampleRate;
        if (!double.IsFinite(step) || step <= 0.0)
            step = 0.0;
        // at the clip's own rate every read is a whole frame played as it is
        if (step == 1.0)
            _cursor = System.Math.Round(_cursor);
        var reader = Reader<S>();
        int channels = typeof(S) == typeof(StereoSample) ? 2 : data.PlayedChannels;

        if (tap.IsStreamed && playing)
        {
            // a cue runs on this machine's own clock, so it waits for its first block rather than skip ahead
            int at = (int)System.Math.Clamp(loop ? _cursor % frames : _cursor, 0.0, frames - 1);
            tap.Expect(at, loop);
            if (!tap.Ready(at))
            {
                buffer.Clear();
                return;
            }
        }

        for (int i = 0; i < buffer.Length; i++)
        {
            if (!playing)
            {
                if (_fadeOut <= 0)
                {
                    buffer[i] = default;
                    continue;
                }
            }

            double position = _cursor;
            if (position >= frames)
            {
                if (loop)
                {
                    position %= frames;
                    _cursor = position;
                }
                else
                {
                    buffer[i] = default;
                    if (playing)
                        _finishedGeneration = generation;
                    _fadeOut = 0;
                    continue;
                }
            }

            var sample = reader.At(tap, position, step, frames, loop, channels);

            float edge = 1f;
            if (_fadeIn > 0)
            {
                edge = 1f - _fadeIn / (float)EdgeFrames;
                _fadeIn--;
            }
            if (!playing)
            {
                edge *= _fadeOut / (float)EdgeFrames;
                _fadeOut--;
            }
            buffer[i] = sample.Multiply(gain * edge);
            _cursor += step;
        }

        if (!playing && _fadeOut <= 0)
            _isActive = false;
    }
}
