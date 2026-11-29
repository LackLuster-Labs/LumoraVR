// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Lumora.Core.Math;
using Lumora.Script;

namespace Lumora.Core.Components.Rig;

// Track angle across frames to avoid half-turn flips; clamp to Min/Max when limits are enabled.
[ComponentCategory("Utility/Rig")]
public class HingeLimit : JointLimit
{
    public readonly Sync<bool> UseLimits = new(true);

    [Quantity(typeof(AngleKind), "°", Stored = "deg")]
    public readonly Sync<float> Min = new(-45f);

    [Quantity(typeof(AngleKind), "°", Stored = "deg")]
    public readonly Sync<float> Max = new(90f);

    private float _angle;

    protected override floatQ Restrict(floatQ rotation)
    {
        var axis = Axis.Value;
        if (axis.LengthSquared < 1e-12f)
            return rotation;
        if (UseLimits.Value && Min.Value == 0f && Max.Value == 0f)
            return floatQ.Identity;
        var free = OneAxis(rotation, axis);
        if (!UseLimits.Value)
            return free;
        var secondary = Secondary;
        var space = (floatQ.AxisAngle(axis, _angle * RigMath.Deg) * RigMath.Look(secondary, axis)).Inverse;
        var d = space * (free * secondary);
        float delta = MathF.Atan2(d.x, d.z) / RigMath.Deg;
        _angle = System.Math.Clamp(_angle + delta, Min.Value, Max.Value);
        return floatQ.AxisAngle(axis, _angle * RigMath.Deg);
    }
}
