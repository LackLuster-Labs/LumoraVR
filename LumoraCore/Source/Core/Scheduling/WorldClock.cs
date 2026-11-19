// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Diagnostics;

namespace Lumora.Core;

// advanced once at the top of each world update
public sealed class WorldClock
{
    // a hitch or debugger pause must not feed a giant step into simulation code
    public const float MaxTimestep = 0.1f;

    // scaled step, clamped to MaxTimestep. simulation reads this
    public float Delta { get; private set; } = 1f / 60f;

    // scaled step, unclamped. accumulators and measurement read this
    public float RawDelta { get; private set; } = 1f / 60f;

    // exponentially smoothed, for rates that shouldn't track single-frame spikes
    public float SmoothDelta { get; private set; } = 1f / 60f;

    // real seconds since the last advance. the step above stops at the platforms cap, 133 ms, however long the frame
    // took, so what moves in real time, a tracked head or a replicated transform, is measured against this -xlinka
    public float WallDelta { get; private set; } = 1f / 60f;

    // seconds of scaled world time since the world started
    public double TotalTime { get; private set; }

    public ulong UpdateIndex { get; private set; }

    public float FramesPerSecond { get; private set; } = 60f;

    private long _advancedAt;

    internal void Advance(double scaledDelta)
    {
        long now = Stopwatch.GetTimestamp();
        if (_advancedAt != 0)
            WallDelta = (float)((now - _advancedAt) / (double)Stopwatch.Frequency);
        _advancedAt = now;

        float raw = (float)scaledDelta;
        RawDelta = raw;
        Delta = raw < 0f ? 0f : (raw > MaxTimestep ? MaxTimestep : raw);
        if (raw > 1e-6f)
        {
            SmoothDelta += (raw - SmoothDelta) * 0.1f;
            FramesPerSecond += (1f / raw - FramesPerSecond) * 0.05f;
        }
        TotalTime += scaledDelta;
        UpdateIndex++;
    }
}
