// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Diagnostics;
using System.Threading;
using Lumora.Core.Logging;

namespace Lumora.Core;

// coupled frames wait on the world up to ActivationMs, decoupled ones draw the last state and lend a slice
// recouples after it fits for a while, a view under refresh rate can also recouple once world work drops
// under the activation threshold. no-world probe frames measure the views real period
// in view-first mode the world stays on its worker and the budget is the period minus view work, overrun
// and fixed slack, compositor wait doesnt count as view work
// second highest recent view cost and overrun so one stall cant shrink the budget - xlinka
public sealed class FrameDecoupler
{
    private const double SliceFloorMs = 1.0;
    private const double SliceCapShare = 0.9;
    private const double SliceGrowMs = 0.25;
    private const double SliceShrink = 0.75;
    private const double OverrunShare = 1.15;
    private const double FitShare = 1.05;
    private const double OwnSmoothing = 0.1;
    // one display frame in this many lends the world nothing while decoupled, its length is what the view holds alone
    private const int ProbeEvery = 16;
    private const double HeldSmoothing = 0.25;
    // a world frame under this never risks parking coupled, see ShouldThread
    public const double CalmMs = ActivationMs * 0.5;
    // view first, the display period less this is what the view and the world split, slack for a late wake
    private const double ViewFirstSlackMs = 0.5;
    // the views own part and the worlds run past its slice, the second highest of this many view frames
    private const int PeakFrames = 8;
    // a view slower than this many refreshes alone is read as this many
    private const int MaxRefreshes = 4;
    // a world frame running past this, 15 updates a second, lets the view go on without it
    public const double ActivationMs = 1000.0 / 15.0;
    // quick world frames in a row before the view waits on the world again
    public const int RecoupleFrames = 60;

    private static volatile FrameDecoupler? s_current;

    private volatile bool _decoupled;
    private int _hold;
    private int _keptUp;
    private int _viewFramesThisWorldFrame;
    private long _worldFrameStarted;
    private double _lastWorldFrameMs;
    private double _sliceMs;
    private double _periodMs = 1000.0 / 60.0;
    private long _episodeStarted;
    private int _episodeWorldFrames;
    private int _episodeViewFrames;
    // the views own part of a display frame, the wall minus what main lent the world, smoothed. -1 = none yet
    private double _ownMs = -1.0;
    private long _viewFrames;
    // what main lent the open world frame so far, and the last whole frames total. the wall of a parked frame counts the
    // view frames it sat through
    private double _workMs;
    private double _lastWorldWorkMs;
    private bool _atRisk;
    // the display frames that lent the world nothing this episode, smoothed. -1 = none yet
    private double _heldMs = -1.0;
    private int _probeIn;
    private bool _probing;
    private bool _viewFirst;
    // the views own busy part of a frame in view first, smoothed. -1 = none yet
    private double _viewBusyMs = -1.0;
    private double _overshootMs = -1.0;
    private readonly PeakWindow _busyPeak = new(PeakFrames);
    private readonly PeakWindow _overshootPeak = new(PeakFrames);
    // the views own part on its quicker frames, the second lowest of the last few. only a view that misses the panel
    // rate even then takes a refresh more
    private readonly PeakWindow _busyLow = new(PeakFrames, lowest: true);

    public FrameDecoupler()
    {
        s_current = this;
    }

    public static FrameDecoupler? Current => s_current;

    // the view is running ahead of the world right now
    public static bool ViewAhead => s_current?._decoupled == true;

    public bool Decoupled => _decoupled;

    public double SliceMs => Volatile.Read(ref _sliceMs);

    public double LastWorldFrameMs => _lastWorldFrameMs;

    // any thread, for the frame watch. display frames drawn so far and how long the view takes of one without the world
    public long ViewFrames => Interlocked.Read(ref _viewFrames);

    public double OwnFrameMs => Volatile.Read(ref _ownMs);

    // the period the view holds with the world left out, the displays when it does better than that
    public double HeldPeriodMs => System.Math.Max(_periodMs, Volatile.Read(ref _heldMs));

    public double LastWorldWorkMs => _lastWorldWorkMs;

    // main thread. a headset paces the frames and the runner can see the wait, see DisplayFrame
    public bool ViewFirst
    {
        get => _viewFirst;
        set
        {
            if (_viewFirst == value)
                return;
            _viewFirst = value;
            Volatile.Write(ref _viewBusyMs, -1.0);
            _overshootMs = -1.0;
            _busyPeak.Clear();
            _overshootPeak.Clear();
            _busyLow.Clear();
            Logger.Log(value
                ? $"View first: the view holds {1000.0 / Engine.DisplayFrameMs:0} fps, the world gets whats left of each frame"
                : "View first: off, the world and the view share the frame as on a monitor");
        }
    }

    public double ViewBusyMs => Volatile.Read(ref _viewBusyMs);

    // main thread. this display frame lends the world nothing, the runner leaves the world parked or unstarted
    public bool Probing => _probing;

    public int Transitions { get; private set; }

    private static long Ticks(double ms) => (long)(ms * Stopwatch.Frequency / 1000.0);

    // at a world frame boundary. allowed = this machine may run the world off main at all. true = run it on the world
    // thread, it stays there through a load and for a recouple run after the last slow frame so one hitch decouples
    public bool ShouldThread(bool allowed, bool atRisk)
    {
        if (!allowed)
        {
            _hold = 0;
            if (_decoupled)
                Recouple("the world has to run on the main thread");
            return false;
        }
        _atRisk = atRisk;
        if (_viewFirst)
            return true;
        bool slow = _lastWorldWorkMs >= CalmMs;
        if (_decoupled || atRisk || slow)
            _hold = RecoupleFrames;
        else if (_hold > 0)
            _hold--;
        return _decoupled || _hold > 0;
    }

    public void FrameStarted(long now)
    {
        _worldFrameStarted = now;
        _viewFramesThisWorldFrame = 1;
        _workMs = 0.0;
    }

    // main thread, after each pump of a frame on the world thread, the time main spent on it
    public void Lent(double ms)
    {
        if (ms > 0.0 && double.IsFinite(ms))
            _workMs += ms;
    }

    // coupled the view waits up to the activation interval, decoupled the world gets its slice
    public long StartDeadline(long now) => now + Ticks(_decoupled || _viewFirst ? _sliceMs : ActivationMs);

    public long SliceDeadline(long now) => now + Ticks(_sliceMs);

    // a display frame went by with the world frame still open
    public void ViewFrameWhileOpen() => _viewFramesThisWorldFrame++;

    public void Parked()
    {
        if (!_decoupled)
            Decouple($"a world frame ran past {ActivationMs:0} ms");
    }

    // a frame that finished in its first slice kept up. under a view that cant hold the display rate alone so did one
    // whose own work would never have parked coupled, while nothing is loading. a view that holds the rate keeps the
    // world beside it till it fits. the wall of a frame run on main is its work
    public void FrameFinished(long now)
    {
        _lastWorldFrameMs = (now - _worldFrameStarted) * 1000.0 / Stopwatch.Frequency;
        _lastWorldWorkMs = _workMs > 0.0 ? System.Math.Min(_workMs, _lastWorldFrameMs) : _lastWorldFrameMs;
        if (!_decoupled)
            return;
        _episodeWorldFrames++;
        bool viewSlow = !_viewFirst && Volatile.Read(ref _heldMs) > _periodMs * OverrunShare;
        if (_viewFramesThisWorldFrame <= 1 || (viewSlow && !_atRisk && _lastWorldWorkMs < CalmMs))
            _keptUp++;
        else
            _keptUp = 0;
        if (_keptUp >= RecoupleFrames)
            Recouple($"{_keptUp} world frames in a row kept up");
    }

    // wallFrameMs is the previous whole display frame and lentMs is the world work it included
    // idleMs is time between drawing and the next frame's first work, or negative when unknown
    // uploadMs is the main thread upload work this frame ran before the world's turn, inside wallFrameMs
    // no-world frames measure the view period rather than count as world overruns - xlinka
    public void DisplayFrame(double wallFrameMs, double periodMs, double lentMs, double idleMs = -1.0, double uploadMs = 0.0)
    {
        if (periodMs > 0.0 && double.IsFinite(periodMs))
            _periodMs = periodMs;
        Interlocked.Increment(ref _viewFrames);
        double lent = lentMs > 0.0 && double.IsFinite(lentMs) ? lentMs : 0.0;
        double own = System.Math.Max(0.0, wallFrameMs - lent);
        if (double.IsFinite(own))
            Volatile.Write(ref _ownMs, _ownMs < 0.0 ? own : _ownMs + (own - _ownMs) * OwnSmoothing);
        bool probed = _probing;
        _probing = false;
        if (_viewFirst && idleMs >= 0.0 && double.IsFinite(idleMs) && double.IsFinite(wallFrameMs))
        {
            if (_decoupled)
                _episodeViewFrames++;
            double upload = uploadMs > 0.0 && double.IsFinite(uploadMs) ? uploadMs : 0.0;
            ShareView(System.Math.Max(0.0, own - idleMs - upload), lent, upload);
            return;
        }
        if (!_decoupled)
            return;
        _episodeViewFrames++;
        if (probed)
        {
            if (wallFrameMs > 0.0 && double.IsFinite(wallFrameMs))
                Volatile.Write(ref _heldMs, _heldMs < 0.0 ? wallFrameMs : _heldMs + (wallFrameMs - _heldMs) * HeldSmoothing);
        }
        else
        {
            double held = HeldPeriodMs;
            double cap = System.Math.Max(SliceFloorMs, held * SliceCapShare);
            if (wallFrameMs > held * OverrunShare)
                Volatile.Write(ref _sliceMs, System.Math.Max(SliceFloorMs, _sliceMs * SliceShrink));
            else if (wallFrameMs < held * FitShare)
                Volatile.Write(ref _sliceMs, System.Math.Min(cap, _sliceMs + SliceGrowMs));
        }
        if (--_probeIn <= 0)
        {
            _probeIn = ProbeEvery;
            _probing = true;
        }
    }

    // view first, the world gets the refreshes the view takes alone less the views own part, never under the floor so
    // it always moves. a view that misses the panel rate even on its quicker frames with that floor, the wake slack
    // left out as it can come in under it, takes that many refreshes whatever the world does, the world gets the rest
    // of the last one and not the floor while main sits out the wait. a slice ends at the worlds next safe point and
    // the hand back takes a wake each way, so what the world really held past its slice comes off the next one too.
    // uploads come in bursts, they stay out of the views own part and only the frame that ran them pays for them
    // - xlinka
    private void ShareView(double viewBusy, double lent, double upload)
    {
        double sample = System.Math.Min(viewBusy, _periodMs * MaxRefreshes);
        double busy = _busyPeak.Add(sample);
        double quick = _busyLow.Add(sample);
        Volatile.Write(ref _viewBusyMs, busy);
        if (lent > 0.0)
            _overshootMs = _overshootPeak.Add(System.Math.Min(System.Math.Max(0.0, lent - _sliceMs), _periodMs));
        int refreshes = System.Math.Clamp((int)System.Math.Ceiling((quick + upload + SliceFloorMs) / _periodMs), 1, MaxRefreshes);
        double budget = System.Math.Max(SliceFloorMs, refreshes * _periodMs - ViewFirstSlackMs);
        double share = budget - busy - upload - System.Math.Max(0.0, _overshootMs);
        Volatile.Write(ref _sliceMs, System.Math.Clamp(share, SliceFloorMs, budget));
    }

    // the last few samples, read as the second highest of them, or the second lowest
    private sealed class PeakWindow
    {
        private readonly double[] _samples;
        private readonly double _sign;
        private int _count, _at;

        public PeakWindow(int size, bool lowest = false)
        {
            _samples = new double[size];
            _sign = lowest ? -1.0 : 1.0;
        }

        public void Clear() => _count = _at = 0;

        public double Add(double sample)
        {
            _samples[_at] = sample;
            _at = (_at + 1) % _samples.Length;
            if (_count < _samples.Length)
                _count++;
            double first = double.MinValue, second = double.MinValue;
            for (int i = 0; i < _count; i++)
            {
                double x = _samples[i] * _sign;
                if (x > first)
                {
                    second = first;
                    first = x;
                }
                else if (x > second)
                    second = x;
            }
            return (_count > 1 ? second : first) * _sign;
        }
    }

    private void Decouple(string why)
    {
        _decoupled = true;
        _keptUp = 0;
        _sliceMs = System.Math.Max(SliceFloorMs, _periodMs * 0.5);
        Volatile.Write(ref _heldMs, -1.0);
        _probeIn = ProbeEvery;
        _probing = false;
        _episodeStarted = Stopwatch.GetTimestamp();
        _episodeWorldFrames = 0;
        _episodeViewFrames = 0;
        Transitions++;
        // view-first parking is routine and should not emit a decoupling log every time - xlinka
        if (!_viewFirst)
            Logger.Log($"View decoupled from the world: {why}, drawing on at {1000.0 / _periodMs:0} fps with {_sliceMs:0.0} ms slices");
    }

    private void Recouple(string why)
    {
        _decoupled = false;
        _keptUp = 0;
        _probing = false;
        Transitions++;
        double seconds = Stopwatch.GetElapsedTime(_episodeStarted).TotalSeconds;
        if (!_viewFirst)
            Logger.Log($"View joined back to the world: {why}, after {seconds:0.0} s, {_episodeWorldFrames} world frames under {_episodeViewFrames} view frames");
    }
}
