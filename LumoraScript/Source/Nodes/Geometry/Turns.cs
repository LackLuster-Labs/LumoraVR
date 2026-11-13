// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Lumora.Core.Math;

namespace Lumora.Script;

internal static class Turns
{
    // normalized, a zero or broken quat becomes identity so NaN never spreads
    public static floatQ Unit(floatQ q)
    {
        float length = q.Length;
        if (!(length > 0f) || !float.IsFinite(length))
            return floatQ.Identity;
        return new floatQ(q.x / length, q.y / length, q.z / length, q.w / length);
    }

    // radians along the shorter turn, 0..pi
    public static float Between(floatQ a, floatQ b)
        => 2f * MathF.Acos(MathF.Min(1f, MathF.Abs(floatQ.Dot(Unit(a), Unit(b)))));

    // opposite directions = half turn about up made perpendicular, so a level direction stays the right way up
    public static floatQ FromTo(float3 from, float3 to)
    {
        from = from.Normalized;
        to = to.Normalized;
        if (from.LengthSquared == 0f || to.LengthSquared == 0f)
            return floatQ.Identity;
        float dot = float3.Dot(from, to);
        if (dot >= 1f - 1e-7f)
            return floatQ.Identity;
        if (dot <= -1f + 1e-7f)
        {
            var level = float3.Up - from * from.y;
            return floatQ.AxisAngle(level.LengthSquared > 1e-6f ? level : Square(from), MathF.PI);
        }
        var axis = float3.Cross(from, to);
        return Unit(new floatQ(axis.x, axis.y, axis.z, 1f + dot));
    }

    // unit direction perpendicular to v, same result every time for the same v
    public static float3 Square(float3 v)
    {
        var other = MathF.Abs(v.x) < 0.9f * v.Length ? float3.Right : float3.Up;
        return float3.Cross(v, other).Normalized;
    }
}
