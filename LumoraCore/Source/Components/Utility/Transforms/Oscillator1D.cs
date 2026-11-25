// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Lumora.Core.Math;
using Lumora.Script;

namespace Lumora.Core.Components.Utility;

[ComponentCategory("Utility/Transforms")]
[DefaultUpdateOrder(-100)]
public class Oscillator1D : Component
{
    public readonly Sync<float> Min;

    public readonly Sync<float> Max;

    // radians per second
    public readonly Sync<float> Speed;

    // radians, for running several out of step
    [Quantity(typeof(AngleKind), "°")]
    public readonly Sync<float> Phase;

    public readonly FieldDrive<float> Target;

    public Oscillator1D()
    {
        Min = new Sync<float>(this, 0f);
        Max = new Sync<float>(this, 1f);
        Speed = new Sync<float>(this, 1f);
        Phase = new Sync<float>(this, 0f);
        Target = new FieldDrive<float>(this) { LocalValueOnly = true };
    }

    public override void OnUpdate(float delta)
    {
        if (!Target.IsLinkValid)
            return;
        float unit = Oscillation.Unit(UtilityClock.Seconds(World), Speed.Value, Phase.Value);
        Target.SetValue(Min.Value + (Max.Value - Min.Value) * unit);
    }
}
