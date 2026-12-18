// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Runtime.InteropServices;
using System.Threading;
using Godot;
using Lumora.Audio;
using LumoraLogger = Lumora.Core.Logging.Logger;

namespace Lumora.Source.Godot;

// mixer thread polls FramesWritable and calls Write, playback object only, that one can be fed from a thread
// node work like make, parent, Play, Stop, free is main-thread only, deferred from any other thread -xlinka
public sealed class GodotAudioDeviceOutput : IAudioDeviceOutput
{
    private const int MixRate = 48000;

    // headroom not latency. godot rounds this up to a power of two anyway, 8192 frames, the mixer only fills to the target below
    private const float BufferSeconds = 0.1f;

    // FILL TARGET. frames at MixRate. Godot mixes 512 at a time, mobile in bigger bursts and starts higher -xlinka
    private const int DesktopTarget = 1536;
    private const int MobileTarget = 3072;
    private const int TargetFloor = 1024;
    private const int TargetCeiling = 4096;
    private const int TargetRaise = 512;
    private const int TargetLower = 256;
    private const long LowerAfterMs = 20_000;
    // fresh playback mixes empty until the first write lands, those skips aren't starvation
    private const long SkipGraceMs = 250;
    // the mixer not writing for longer than the ceiling could ever cover is the whole process stopped, a collection
    // or the machine paging. no fill target rides that out, raising for it left every sound 50 ms later for three
    // minutes. skips counted just after one still belong to it -xlinka
    private const long FrozenMs = TargetCeiling * 1000L / MixRate;
    private const long FrozenGraceMs = 250;

    private volatile AudioStreamPlayer? _player;
    private volatile AudioStreamGeneratorPlayback? _playback;
    private volatile bool _started;

    // one queued resume at a time. mixer thread sees a dead player on every 1 ms poll and without the latch thats a
    // thousand fucking deferred calls a second -xlinka
    private int _resumePending;
    private int _restarts;

    // mixer thread owns these, except what Start and a fresh open set on main before the playback is published
    private volatile int _capacity;
    private volatile int _target;
    private volatile int _queued;
    private int _skipsSeen;
    private int _underruns;
    private long _openedAt;
    private long _lastStarvedAt;
    private long _lastWriteAt;
    private long _frozenAt = long.MinValue / 2;

    public int SampleRate => MixRate;

    // as of the mixer's last poll, at most 1 ms old
    public int FramesQueued => _started && _playback != null ? _queued : 0;

    public double LatencySeconds => (double)FramesQueued / MixRate + _outputLatency;

    public int Underruns => Volatile.Read(ref _underruns);

    private volatile float _outputLatency;

    public int Restarts => Volatile.Read(ref _restarts);

    private const long LiveCheckMs = 50;
    private long _liveCheckedAt;

    public int FramesWritable
    {
        get
        {
            if (!_started) return 0;

            var playback = _playback;
            if (playback == null) return 0;

            try
            {
                // checked a few times a second not every 1 ms poll, it takes the audio server lock and the object
                // table lock -xlinka
                long now = System.Environment.TickCount64;
                if (now - _liveCheckedAt >= LiveCheckMs)
                {
                    var player = _player;
                    if (player == null || !GodotObject.IsInstanceValid(player) || !player.Playing
                        || !GodotObject.IsInstanceValid(playback))
                    {
                        RequestResume();
                        return 0;
                    }
                    _liveCheckedAt = now;
                    CheckSkips(playback, now);
                }

                int available = playback.GetFramesAvailable();
                int capacity = _capacity;
                if (available > capacity)
                    _capacity = capacity = available;
                int queued = capacity - available;
                _queued = queued;
                int target = Math.Min(_target, capacity);
                return Math.Max(0, target - queued);
            }
            catch
            {
                // throwing here takes the mixer thread and the session down
                return 0;
            }
        }
    }

    public void Write(ReadOnlySpan<StereoSample> frames)
    {
        if (frames.IsEmpty) return;

        var playback = _playback;
        if (playback == null) return;

        try
        {
            if (!GodotObject.IsInstanceValid(playback))
            {
                RequestResume();
                return;
            }

            playback.PushBuffer(MemoryMarshal.Cast<StereoSample, Vector2>(frames));
            _queued += frames.Length;
            _lastWriteAt = System.Environment.TickCount64;
        }
        catch
        {
            // refused buffer = dropped frame, not a crash
        }
    }

    public void Start()
    {
        if (_target == 0)
        {
            _target = Lumora.Core.Engine.IsMobilePlatform ? MobileTarget : DesktopTarget;
            Volatile.Write(ref _lastStarvedAt, System.Environment.TickCount64);
        }
        _started = true;
        if (IsMainThread())
            OpenOnMainThread();
        else
            Callable.From(OpenOnMainThread).CallDeferred();
    }

    public void Stop()
    {
        _started = false;
        _playback = null;
        if (IsMainThread())
            CloseOnMainThread();
        else
            Callable.From(CloseOnMainThread).CallDeferred();
    }

    private static bool IsMainThread() => OS.GetThreadCallerId() == OS.GetMainThreadId();

    private void OpenOnMainThread()
    {
        Volatile.Write(ref _resumePending, 0);
        if (!_started) return;

        try
        {
            if (global::Godot.Engine.GetMainLoop() is not SceneTree tree || tree.Root == null)
                return;

            var player = _player;
            if (player == null || !GodotObject.IsInstanceValid(player))
            {
                player = new AudioStreamPlayer
                {
                    Name = "LumoraAudioOutput",
                    Bus = "Master",
                    ProcessMode = Node.ProcessModeEnum.Always,
                    Stream = new AudioStreamGenerator
                    {
                        MixRate = MixRate,
                        BufferLength = BufferSeconds,
                    },
                };
                _player = player;
            }

            if (player.GetParent() == null)
                tree.Root.AddChild(player);

            bool fresh = !player.Playing;
            if (fresh)
                player.Play();

            try { _outputLatency = (float)AudioServer.GetOutputLatency(); }
            catch (Exception) { _outputLatency = 0f; }

            // playback only exists while playing and every Play makes a fresh one so fetch it here and dont cache it
            // at build time, fucking annoying
            var playback = player.HasStreamPlayback()
                ? player.GetStreamPlayback() as AudioStreamGeneratorPlayback
                : null;

            if (playback != null && fresh)
            {
                // fresh ring is empty and the mixer cant reach it till its published below, so free room = real size
                _capacity = playback.GetFramesAvailable();
                _queued = 0;
                Volatile.Write(ref _openedAt, System.Environment.TickCount64);
            }

            _playback = playback;

            if (playback == null)
                LumoraLogger.Warn("GodotAudioDeviceOutput: the output stream gave no playback; nothing will be heard");
        }
        catch (Exception ex)
        {
            LumoraLogger.Error($"GodotAudioDeviceOutput: could not open the audio device: {ex.Message}");
        }
    }

    private void CloseOnMainThread()
    {
        var player = _player;
        _player = null;
        _playback = null;
        Volatile.Write(ref _resumePending, 0);

        if (player == null || !GodotObject.IsInstanceValid(player)) return;

        try
        {
            if (player.Playing)
                player.Stop();
            player.QueueFree();
        }
        catch (Exception ex)
        {
            LumoraLogger.Warn($"GodotAudioDeviceOutput: could not close the audio device cleanly: {ex.Message}");
        }
    }

    private void RequestResume()
    {
        if (Interlocked.Exchange(ref _resumePending, 1) != 0) return;

        _playback = null;
        Callable.From(ResumeOnMainThread).CallDeferred();
    }

    private void ResumeOnMainThread()
    {
        Volatile.Write(ref _resumePending, 0);
        if (!_started) return;

        // counted before the reopen while the player still shows why, the generator ran dry long enough for the
        // platform to end the stream
        var player = _player;
        if (player != null && GodotObject.IsInstanceValid(player) && !player.Playing)
        {
            Interlocked.Increment(ref _restarts);
            LumoraLogger.Log($"GodotAudioDeviceOutput: generator starved, restarted the player (restart {Restarts})");
        }

        OpenOnMainThread();
    }

    // mixer thread, from the live check. every Play restarts the skip count at zero so a count that went down just
    // resets the baseline
    private void CheckSkips(AudioStreamGeneratorPlayback playback, long now)
    {
        int skips = playback.GetSkips();
        int seen = _skipsSeen;
        _skipsSeen = skips;
        if (skips < seen || now - Volatile.Read(ref _openedAt) < SkipGraceMs)
            return;

        if (skips > seen)
        {
            Interlocked.Add(ref _underruns, skips - seen);
            if (now - _lastWriteAt > FrozenMs)
                _frozenAt = now;
            if (now - _frozenAt > FrozenGraceMs)
            {
                _target = Math.Min(TargetCeiling, _target + TargetRaise);
                Volatile.Write(ref _lastStarvedAt, now);
            }
        }
        else if (now - Volatile.Read(ref _lastStarvedAt) >= LowerAfterMs && _target > TargetFloor)
        {
            _target = Math.Max(TargetFloor, _target - TargetLower);
            Volatile.Write(ref _lastStarvedAt, now);
        }
    }
}
