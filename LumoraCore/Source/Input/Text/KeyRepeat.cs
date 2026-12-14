// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;

namespace Lumora.Core.Input;

// repeat only after a fresh press so focusing with a held key cannot begin deletion
// schedule from press time on the world clock; skip overdue ticks after CatchUp - xlinka
public struct KeyRepeat
{
    public const float DefaultDelay = 0.45f;
    public const float DefaultInterval = 0.05f;
    // seconds. a 200 ms hitch costs no characters, a 2 s load doesn't empty the field when it ends
    public const double CatchUp = 0.25;
    // a tick due within this of the frame still fires in it, float delay/interval error would push boundary ticks a frame late
    private const double Slack = 1e-4;

    private bool _armed;
    private double _next;

    public void Begin(double now, float delay = DefaultDelay)
    {
        _armed = double.IsFinite(now);
        _next = now + (float.IsFinite(delay) ? MathF.Max(0f, delay) : DefaultDelay);
    }

    public void Reset() => _armed = false;

    public int Advance(bool held, double now, float interval = DefaultInterval)
    {
        if (!held) Reset();
        if (!_armed || !double.IsFinite(now)) return 0;
        double step = float.IsFinite(interval) ? MathF.Max(0.01f, interval) : DefaultInterval;
        double behind = now - CatchUp - _next;
        if (behind > 0.0)
            _next += System.Math.Ceiling(behind / step) * step;
        int count = 0;
        while (_next <= now + Slack)
        {
            count++;
            _next += step;
        }
        return count;
    }
}
