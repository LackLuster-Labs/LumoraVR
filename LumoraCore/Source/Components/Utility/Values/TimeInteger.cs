// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Lumora.Core.Math;

namespace Lumora.Core.Components.Utility;

[ComponentCategory("Utility/Values")]
[DefaultUpdateOrder(-100)]
public class TimeInteger : Component
{
    // counts per second
    public readonly Sync<float> Scale;

    // wrap to 0 after this many counts, <= 0 counts forever
    public readonly Sync<int> Repeat;

    public readonly Sync<bool> PingPong;

    public readonly FieldDrive<int> Target;

    public TimeInteger()
    {
        Scale = new Sync<float>(this, 1f);
        Repeat = new Sync<int>(this, 0);
        PingPong = new Sync<bool>(this, false);
        Target = new FieldDrive<int>(this) { LocalValueOnly = true };
    }

    public override void OnUpdate(float delta)
    {
        if (!Target.IsLinkValid)
            return;

        // wall clock anchored so the raw count is in the tens of billions and overflows int. wrap in long then narrow
        long raw = (long)System.Math.Floor(UtilityClock.Seconds(World) * Scale.Value);
        int repeat = Repeat.Value;
        int count;
        if (repeat > 0)
        {
            long twice = repeat * 2L;
            bool descending = PingPong.Value && ((raw % twice) + twice) % twice >= repeat;
            count = (int)(((raw % repeat) + repeat) % repeat);
            if (descending)
                count = repeat - 1 - count;
        }
        else
        {
            count = (int)System.Math.Clamp(raw, int.MinValue, int.MaxValue);
        }
        Target.SetValue(count);
    }
}
