// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Lumora.Core.Math;
using Lumora.Script;

namespace Lumora.Core.Components.Rig;

// the main axis may swing out of its rest direction by Limit degrees, and twist about itself by TwistLimit -xlinka
[ComponentCategory("Utility/Rig")]
public class SwingLimit : JointLimit
{
    [Quantity(typeof(AngleKind), "°", Stored = "deg")]
    public readonly Sync<float> Limit = new(45f);

    [Quantity(typeof(AngleKind), "°", Stored = "deg")]
    public readonly Sync<float> TwistLimit = new(180f);

    protected override floatQ Restrict(floatQ rotation)
    {
        var swung = Swing(rotation);
        return Twist(swung, Axis.Value, Secondary, TwistLimit.Value);
    }

    private floatQ Swing(floatQ rotation)
    {
        var axis = Axis.Value;
        if (axis.LengthSquared < 1e-12f || MathF.Abs(rotation.w) >= 0.9999999f)
            return rotation;
        float limit = Limit.Value;
        if (limit >= 180f)
            return rotation;
        var swingAxis = rotation * axis;
        var swing = RigMath.FromTo(axis, swingAxis);
        var allowed = RigMath.RotateTowards(floatQ.Identity, swing, limit);
        var back = RigMath.FromTo(swingAxis, allowed * axis);
        return (back * rotation).Normalized;
    }
}
