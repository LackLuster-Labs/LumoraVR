// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Diagnostics;

namespace Lumora.Source.Godot.Bootstrap;

internal sealed class PhysicsStepPacer
{
    private const int MostSteps = 8;
    private const double StepBudgetMs = 1000.0 / 60.0;

    private long _firstTick;
    private long _lastTick;
    private ulong _lastFrames;
    private double _stepMs = -1;

    public int Cap { get; private set; } = MostSteps;

    // last measured step on main, callbacks included, negative before the first
    public double StepMs => _stepMs;

    // the most one engine advance catches up, also the ceiling for a world frame spread over several view frames
    public double MaxAdvance => (double)MostSteps / Math.Max(global::Godot.Engine.PhysicsTicksPerSecond, 1);

    public void OnTick()
    {
        long now = Stopwatch.GetTimestamp();
        if (_firstTick == 0)
            _firstTick = now;
        _lastTick = now;
    }

    // call at the start of the frame's process pass, after its steps. returns the engine advance
    public double BeginFrame(double delta, double wallSeconds)
    {
        ulong frames = global::Godot.Engine.GetPhysicsFrames();
        int steps = _lastFrames == 0 ? 0 : (int)Math.Min(frames - _lastFrames, int.MaxValue);
        _lastFrames = frames;

        if (steps > 0 && _firstTick != 0)
        {
            // two or more ticks, tick to tick is a whole step. one tick, up to now, near enough
            long span = steps > 1 ? _lastTick - _firstTick : Stopwatch.GetTimestamp() - _firstTick;
            double ms = span * 1000.0 / Stopwatch.Frequency / Math.Max(steps - 1, 1);
            _stepMs = _stepMs < 0 ? ms : _stepMs * 0.8 + ms * 0.2;
        }
        _firstTick = 0;

        bool capped = steps >= Cap;
        int cap = _stepMs <= 0 ? MostSteps : Math.Clamp((int)(StepBudgetMs / _stepMs), 1, MostSteps);
        if (cap != Cap)
        {
            Cap = cap;
            global::Godot.Engine.MaxPhysicsStepsPerFrame = cap;
        }

        if (!capped || wallSeconds <= delta)
            return delta;
        int rate = Math.Max(global::Godot.Engine.PhysicsTicksPerSecond, 1);
        return Math.Min(wallSeconds, (double)MostSteps / rate);
    }
}
