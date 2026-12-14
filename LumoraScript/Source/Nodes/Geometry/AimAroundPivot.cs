// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Lumora.Core.Math;

namespace Lumora.Script;

[Node("Math/Geometry/Aim Around Pivot", Description = "The turn about pivot that swings the line through point along direction until it passes through target: aiming a barrel that sits off a turret's pivot.")]
[FormerName("RotationAtTargetPoint")]
public sealed class AimAroundPivot : ValueNode
{
    [return: Port("rotation")]
    public static floatQ Run(float3 pivot, float3 point, [Default(0, 0, 1)] float3 direction, float3 target, out bool reaches)
    {
        reaches = false;
        var d = direction.Normalized;
        if (d.LengthSquared == 0f)
            return floatQ.Identity;

        float reach = float3.Distance(pivot, target);
        var nearest = point + d * float3.Dot(pivot - point, d);
        float missSquared = (nearest - pivot).LengthSquared;
        float h2 = reach * reach - missSquared;
        if (!(h2 >= 0f))
            return floatQ.Identity;

        reaches = true;
        var spot = nearest + d * MathF.Sqrt(h2);
        return Turns.FromTo(spot - pivot, target - pivot);
    }
}
