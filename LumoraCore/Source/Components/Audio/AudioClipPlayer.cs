// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Runtime.InteropServices;
using Lumora.Audio;
using Lumora.Core.Assets;
using Lumora.Core.Media;

namespace Lumora.Core.Components.Audio;

// THE CLOCK IS NOT HERE, SyncPlayback is it. audio cursor chases it and jumps with a crossfade past 0.1 s drift
// NOTHING ON THE AUDIO THREAD TOUCHES A SYNC MEMBER, transport is sampled per world frame with its DSP time -xlinka
[ComponentCategory("Audio")]
public sealed class AudioClipPlayer : Component, IWorldAudioDataSource, IPlayable
{
    public readonly AssetRef<AudioClip> Clip;

    public readonly SyncPlayback Playback;

    public readonly Sync<bool> Loop;

    public readonly Sync<float> Speed;

    // seconds of cursor drift from the shared clock before snapping back. below this a correction is more audible
    // than the drift
    private const double DriftTolerance = 0.1;

    // overlap frames on a cursor jump, hides the discontinuity, ~5 ms doubled at 48 kHz
    private const int CrossfadeFrames = 256;

    // a streamed clip's tap is a decoder and an open file, kept while playing and this many seconds after so
    // pause/play is free
    // then released, so a world full of paused long clips holds no files open
    private const double TapIdleSeconds = 30.0;

    // fade-in frames when sound resumes after waiting for a streamed clip to decode at the seek target
    private const int ResumeFadeFrames = 256;

    private readonly object _transportLock = new object();

    private AudioClipData? _clipData;
    private ClipTap? _tap;
    private double _transportPosition;
    private double _transportDspTime;
    private double _transportSpeed = 1.0;
    private double _clipLength;
    private bool _transportLoop;
    private bool _cursorValid;

    private volatile bool _isActive;

    // audio thread only, after the snapshot at the top of Read
    private double _cursor;
    private StereoSample[] _fade = new StereoSample[CrossfadeFrames];
    private WideSample[]? _wideFade;
    private ClipInterpolator<StereoSample>? _stereoReader;
    private ClipInterpolator<WideSample>? _wideReader;
    private bool _waited;

    // the clip's channels for the mixer, written by the world frame and read before every pull
    private volatile int _channels = 2;
    private volatile uint _channelMask;

    // world thread
    private double _lastPlayed = double.NegativeInfinity;

    // mirror into Playback only on a real change, a peer barred from the transport would retry forever and the others
    // would all post the same write
    private bool _mirrorKnown;
    private bool _lastLoop;
    private float _lastSpeed;

    public AudioClipPlayer()
    {
        Clip = new AssetRef<AudioClip>(this);
        Playback = new SyncPlayback();
        Loop = new Sync<bool>(this, false);
        Speed = new Sync<float>(this, 1f);
    }

    public AudioClip? ClipAsset => Clip.Asset;

    public AudioClipData? ClipData => Clip.Asset?.Data;

    public bool IsClipReady => Clip.Asset?.IsReady == true;

    public string? LoadError => (Clip.Target as IUrlAssetProvider)?.LoadFailure ?? Clip.Asset?.FailureReason;

    // TRANSPORT

    public float Position
    {
        get => Playback.Position;
        set => Playback.Seek(value);
    }

    public double ClipLength
    {
        get
        {
            double duration = Clip.Asset?.Duration ?? 0.0;
            return duration > 0.0 ? duration : -1.0;
        }
    }

    public bool IsStreaming => false;

    public bool IsPlaying => Playback.IsPlaying;

    public bool IsFinished => Playback.IsFinished;

    public float NormalizedPosition
    {
        get => Playback.HasLength ? Playback.NormalizedPosition : -1f;
        set
        {
            if (Playback.HasLength)
                Playback.NormalizedPosition = value;
        }
    }

    // authored sync members replicate and save, Playback follows them, not the other way round
    float IPlayable.Speed
    {
        get => Speed.Value;
        set => Speed.Value = value;
    }

    bool IPlayable.Loop
    {
        get => Loop.Value;
        set => Loop.Value = value;
    }

    [SyncMethod]
    public void Play() => Playback.Play();

    [SyncMethod]
    public void Stop() => Playback.Stop();

    [SyncMethod]
    public void Pause() => Playback.Pause();

    [SyncMethod]
    public void Resume() => Playback.Resume();

    [SyncMethod]
    public void TogglePlayback() => Playback.TogglePlayback();

    // WORLD FRAME

    public override void OnCommonUpdate()
    {
        base.OnCommonUpdate();

        var asset = Clip.Asset;
        var data = asset != null && asset.IsReady ? asset.Data : null;

        // pushed every frame not on ref change, the asset can rebuild in place on a reload or import finishing
        // without the ref moving
        // and a stale length wraps every sample to the wrong place, fun
        Playback.Length = data != null ? (float)data.Duration : -1f;

        MirrorAuthoredState();

        var world = World;
        bool background = world != null && world.Focus == Lumora.Core.World.WorldFocus.Background;
        bool playing = data != null && Enabled.Value && !background && Playback.IsPlaying;

        double dsp = Engine.Current?.AudioSystem?.Simulator.DspTime ?? 0.0;
        double now = world?.Time.TotalTime ?? 0.0;
        if (playing)
            _lastPlayed = now;
        bool keepTap = data != null && (!data.IsStreamed || now - _lastPlayed < TapIdleSeconds);
        ClipTap? tap;

        lock (_transportLock)
        {
            if (!ReferenceEquals(_clipData, data))
            {
                _clipData = data;
                _tap?.Dispose();
                _tap = null;
                // new clip, new timeline, nothing to crossfade from
                _cursorValid = false;
            }
            if (keepTap && _tap == null)
            {
                _tap = data!.OpenTap();
            }
            else if (!keepTap && _tap != null)
            {
                _tap.Dispose();
                _tap = null;
            }
            tap = _tap;
            _transportPosition = Playback.Position;
            _transportDspTime = dsp;
            _transportSpeed = Playback.Speed;
            _transportLoop = Playback.LoopMode != PlaybackLoopMode.Once;
            _clipLength = data?.Duration ?? 0.0;
            if (!playing)
                _cursorValid = false;
        }

        _isActive = playing;
        _channels = data != null ? data.PlayedChannels : 2;
        _channelMask = data?.ChannelMask ?? 0;

        // paused or stopped, a streamed clip is decoded where it sits, so play starts on sound
        if (!playing && tap is { IsStreamed: true } && data != null)
            tap.Expect((int)System.Math.Clamp(Playback.Position * (double)data.SampleRate, 0.0, data.FrameCount - 1), Playback.LoopMode != PlaybackLoopMode.Once);
    }

    private void MirrorAuthoredState()
    {
        bool loop = Loop.Value;
        float speed = Speed.Value;
        if (!float.IsFinite(speed))
            speed = 1f;

        if (_mirrorKnown && loop == _lastLoop && speed == _lastSpeed)
            return;

        _mirrorKnown = true;
        _lastLoop = loop;
        _lastSpeed = speed;

        // both setters no-op on an equal value, so the first pass after load/join is free and only a real edit moves the transport
        Playback.LoopMode = loop ? PlaybackLoopMode.Loop : PlaybackLoopMode.Once;
        Playback.Speed = speed;
    }

    public override void OnStart()
    {
        base.OnStart();
        if (Slot != null)
            Slot.OnActiveChanged += HandleActiveChanged;
    }

    // an inactive slot stops the updates that would have caught this
    private void HandleActiveChanged(Slot slot, bool active)
    {
        if (!active || !(Slot?.IsActive ?? false))
            _isActive = false;
    }

    public override void OnDisabled()
    {
        base.OnDisabled();
        // OnCommonUpdate doesn't run while disabled, otherwise the audio thread keeps reading the last playing
        // snapshot
        // and the idle timer never releases a streamed tap
        _isActive = false;
        lock (_transportLock)
        {
            if (_tap is { IsStreamed: true })
            {
                _tap.Dispose();
                _tap = null;
            }
        }
        _lastPlayed = double.NegativeInfinity;
    }

    public override void OnDestroy()
    {
        if (Slot != null)
            Slot.OnActiveChanged -= HandleActiveChanged;
        _isActive = false;
        lock (_transportLock)
        {
            _clipData = null;
            _tap?.Dispose();
            _tap = null;
            _cursorValid = false;
        }
        base.OnDestroy();
    }

    // AUDIO THREAD

    public int ChannelCount => _channels;

    public uint ChannelMask => _channelMask;

    public bool IsActive => _isActive;

    public void Read(Span<StereoSample> buffer, AudioSimulator simulator) => ReadFrames(buffer, simulator);

    // a clip of more than two channels, every one of them
    public void Read(Span<WideSample> buffer, AudioSimulator simulator) => ReadFrames(buffer, simulator);

    // one body for stereo and wide frames, same steps on the same numbers, only the frame type differs
    private void ReadFrames<S>(Span<S> buffer, AudioSimulator simulator) where S : unmanaged, IAudioSample<S>
    {
        AudioClipData? clip;
        ClipTap? tap;
        double expected;
        double speed;
        double length;
        bool loop;
        bool resync;

        lock (_transportLock)
        {
            clip = _clipData;
            tap = _tap;
            if (clip == null || tap == null || !_isActive)
            {
                _cursorValid = false;
                buffer.Clear();
                return;
            }

            length = _clipLength;
            loop = _transportLoop;
            speed = _transportSpeed;

            // transport was read on the world thread a fraction of a frame ago, device clock gives the elapsed part
            // a stalled world thread sends no snapshot so the last one runs on, a hitch isnt a gap and a click
            // slot inactive or component off stops it from the world side instead -xlinka
            double elapsed = simulator.DspTime - _transportDspTime;
            if (elapsed < 0.0 || double.IsNaN(elapsed))
                elapsed = 0.0;
            expected = _transportPosition + elapsed * speed;

            resync = !_cursorValid;
            _cursorValid = true;
        }

        if (length <= 0.0 || clip.FrameCount <= 0)
        {
            buffer.Clear();
            return;
        }

        expected = loop ? Wrap(expected, length) : System.Math.Clamp(expected, 0.0, length);

        bool jump = resync || Drift(_cursor, expected, length, loop) > DriftTolerance;
        if (resync)
            _cursor = expected;

        double step = speed * clip.SampleRate / simulator.SampleRate;
        if (double.IsNaN(step) || double.IsInfinity(step))
            step = 0.0;
        var reader = Reader<S>();
        // a stereo read is the clip already folded to two, a mono one on both sides
        int channels = typeof(S) == typeof(StereoSample) ? 2 : clip.PlayedChannels;

        if (tap.IsStreamed)
        {
            int at = (int)System.Math.Clamp((jump ? expected : _cursor) * clip.SampleRate, 0.0, clip.FrameCount - 1);
            tap.Expect(at, loop);
            if (!tap.Ready(at))
            {
                // transport keeps going, the next read picks up from wherever it is by then
                lock (_transportLock)
                    _cursorValid = false;
                _waited = true;
                buffer.Clear();
                return;
            }
            if (_waited)
            {
                _waited = false;
                _cursor = expected;
                double resumed = Render(buffer, reader, tap, clip, StartFrame(_cursor, clip, step), step, loop, channels);
                _cursor = Settle(resumed, clip, loop);
                int fade = System.Math.Min(ResumeFadeFrames, buffer.Length);
                for (int i = 0; i < fade; i++)
                    buffer[i] = buffer[i].Multiply((i + 1) / (float)fade);
                return;
            }
        }

        if (jump && !resync)
        {
            // render the tail of the old position, then jump and render the real buffer over it
            // same material at the same rate so it's a crossfade, not a dip to silence
            int fade = System.Math.Min(CrossfadeFrames, buffer.Length);
            Span<S> old = FadeBuffer<S>(fade);
            Render(old, reader, tap, clip, StartFrame(_cursor, clip, step), step, loop, channels);

            _cursor = expected;
            double end = Render(buffer, reader, tap, clip, StartFrame(_cursor, clip, step), step, loop, channels);
            _cursor = Settle(end, clip, loop);

            for (int i = 0; i < fade; i++)
                buffer[i] = old[i].LerpTo(buffer[i], (i + 1) / (float)fade);
            return;
        }

        double finish = Render(buffer, reader, tap, clip, StartFrame(_cursor, clip, step), step, loop, channels);
        _cursor = Settle(finish, clip, loop);
    }

    private Span<S> FadeBuffer<S>(int length) where S : unmanaged
        => typeof(S) == typeof(StereoSample)
            ? MemoryMarshal.Cast<StereoSample, S>(_fade.AsSpan(0, length))
            : MemoryMarshal.Cast<WideSample, S>((_wideFade ??= new WideSample[CrossfadeFrames]).AsSpan(0, length));

    private ClipInterpolator<S> Reader<S>() where S : unmanaged, IAudioSample<S>
        => typeof(S) == typeof(StereoSample)
            ? (ClipInterpolator<S>)(object)(_stereoReader ??= new ClipInterpolator<StereoSample>())
            : (ClipInterpolator<S>)(object)(_wideReader ??= new ClipInterpolator<WideSample>());

    // at the clips own rate reads land on whole frames and play them as is, the transports fractional frame is half a
    // sample of timing, inaudible
    // reading between frames would only filter them -xlinka
    private static double StartFrame(double seconds, AudioClipData clip, double step)
    {
        double frame = seconds * clip.SampleRate;
        return step == 1.0 ? System.Math.Round(frame) : frame;
    }

    // walks in FRAMES and returns the end position, so the caller keeps one cursor and never re-derives it from
    // rounded seconds
    private static double Render<S>(Span<S> target, ClipInterpolator<S> reader, ClipTap tap, AudioClipData clip, double startFrame,
        double step, bool loop, int channels)
        where S : unmanaged, IAudioSample<S>
    {
        int frames = clip.FrameCount;
        double position = startFrame;
        for (int i = 0; i < target.Length; i++)
        {
            // past the end of a clip that does not loop is silence
            target[i] = loop || position < frames ? reader.At(tap, position, step, frames, loop, channels) : default;
            position += step;
        }
        return position;
    }

    private static double Settle(double endFrame, AudioClipData clip, bool loop)
    {
        double seconds = endFrame / clip.SampleRate;
        if (!double.IsFinite(seconds))
            return 0.0;
        // an unwrapped looping cursor eventually runs out of double precision, and the drift check compares against a
        // wrapped transport
        return loop ? Wrap(seconds, clip.Duration) : seconds;
    }

    private static double Wrap(double value, double length)
    {
        if (length <= 0.0 || !double.IsFinite(value))
            return 0.0;
        double wrapped = value % length;
        return wrapped < 0.0 ? wrapped + length : wrapped;
    }

    // looping: one sample before the end and one after are neighbours, not a whole clip apart
    private static double Drift(double cursor, double expected, double length, bool loop)
    {
        double direct = System.Math.Abs(cursor - expected);
        if (!loop || length <= 0.0)
            return direct;
        return System.Math.Min(direct, length - direct);
    }
}
