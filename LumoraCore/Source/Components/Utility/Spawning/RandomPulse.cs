// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Lumora.Script;

namespace Lumora.Core.Components.Utility;

[ComponentCategory("Utility/Spawning")]
[DefaultUpdateOrder(-100)]
public class RandomPulse : Component
{
    // seconds
    [Quantity(typeof(TimeKind))]
    public readonly Sync<float> MinInterval;

    // seconds
    [Quantity(typeof(TimeKind))]
    public readonly Sync<float> MaxInterval;

    // seconds
    [Quantity(typeof(TimeKind))]
    public readonly Sync<float> PulseLength;

    // authority writes this
    public readonly Sync<long> NextPulseTicks;

    public readonly FieldDrive<bool> Target;

    private readonly Random _random = new();

    public RandomPulse()
    {
        MinInterval = new Sync<float>(this, 0.5f);
        MaxInterval = new Sync<float>(this, 5f);
        PulseLength = new Sync<float>(this, 0.2f);
        NextPulseTicks = new Sync<long>(this, 0L);
        Target = new FieldDrive<bool>(this) { LocalValueOnly = true };
    }

    public override void OnUpdate(float delta)
    {
        double now = UtilityClock.Seconds(World);
        double start = NextPulseTicks.Value / (double)TimeSpan.TicksPerSecond;
        double end = start + System.Math.Max(0f, PulseLength.Value);

        if (World?.IsAuthority == true && (NextPulseTicks.Value == 0L || now >= end))
            ScheduleNext(now);

        Target.SetValue(now >= start && now < end);
    }

    private void ScheduleNext(double now)
    {
        float min = System.Math.Max(0f, MinInterval.Value);
        float max = System.Math.Max(min, MaxInterval.Value);
        double next = now + min + _random.NextDouble() * (max - min);
        NextPulseTicks.Value = (long)(next * TimeSpan.TicksPerSecond);
    }
}
