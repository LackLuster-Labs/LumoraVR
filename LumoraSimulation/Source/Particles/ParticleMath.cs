// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Lumora.Core.Math;

namespace Lumora.Simulation.Particles;

public static class ParticleMath
{
    // for bounds a user or a package sets, below min is min, else above max is max
    // never throws when they cross, System.Math.Clamp would throw every bloody chunk -xlinka
    public static float Clamp(float value, float min, float max)
    {
        if (value < min)
            return min;
        if (value > max)
            return max;
        return value;
    }

    public static float3 Clamp(in float3 value, in float3 min, in float3 max)
        => new float3(Clamp(value.x, min.x, max.x), Clamp(value.y, min.y, max.y), Clamp(value.z, min.z, max.z));

    // built from basis columns not floatQ.LookRotation, that assembles from basis ROWS and returns the fucking
    // inverse -xlinka
    public static floatQ FromForwardUp(in float3 forward, in float3 up)
    {
        var f = forward;
        float flen = f.Length;
        if (flen < 1e-6f)
            return floatQ.Identity;
        f /= flen;

        var r = float3.Cross(up, f);
        float rlen = r.Length;
        if (rlen < 1e-6f)
        {
            // forward parallel to up, any roll works so pick a stable one
            r = float3.Cross(MathF.Abs(f.y) > 0.9f ? float3.Forward : float3.Up, f);
            rlen = r.Length;
            if (rlen < 1e-6f)
                return floatQ.Identity;
        }
        r /= rlen;
        var u = float3.Cross(f, r);

        // basis as columns m[row, col], col0 = right, col1 = up, col2 = forward
        float m00 = r.x, m10 = r.y, m20 = r.z;
        float m01 = u.x, m11 = u.y, m21 = u.z;
        float m02 = f.x, m12 = f.y, m22 = f.z;

        float trace = m00 + m11 + m22;
        floatQ q;
        if (trace > 0f)
        {
            float s = MathF.Sqrt(trace + 1f) * 2f;
            q = new floatQ((m21 - m12) / s, (m02 - m20) / s, (m10 - m01) / s, 0.25f * s);
        }
        else if (m00 > m11 && m00 > m22)
        {
            float s = MathF.Sqrt(1f + m00 - m11 - m22) * 2f;
            q = new floatQ(0.25f * s, (m01 + m10) / s, (m02 + m20) / s, (m21 - m12) / s);
        }
        else if (m11 > m22)
        {
            float s = MathF.Sqrt(1f + m11 - m00 - m22) * 2f;
            q = new floatQ((m01 + m10) / s, 0.25f * s, (m12 + m21) / s, (m02 - m20) / s);
        }
        else
        {
            float s = MathF.Sqrt(1f + m22 - m00 - m11) * 2f;
            q = new floatQ((m02 + m20) / s, (m12 + m21) / s, 0.25f * s, (m10 - m01) / s);
        }
        return q.Normalized;
    }

    // guards a zero-width edge range
    public static float SmoothStep(float edge0, float edge1, float x)
    {
        float t = System.Math.Clamp((x - edge0) / MathF.Max(edge1 - edge0, 1e-5f), 0f, 1f);
        return t * t * (3f - 2f * t);
    }

    // stable [0, 1) from a per-particle seed, same seed same value forever
    public static float Seed01(uint seed)
    {
        // one xorshift-multiply round so neighbouring seeds don't give neighbouring values
        seed ^= seed >> 16;
        seed *= 0x7FEB352Du;
        seed ^= seed >> 15;
        return (seed >> 8) * (1f / 16777216f);
    }

    // keeps direction's magnitude
    public static float3 BlendDirection(in float3 direction, in float3 target, float weight)
    {
        float magnitude = direction.Length;
        if (magnitude < 1e-6f)
            return target * 0f;
        var blended = direction / magnitude + (target - direction / magnitude) * System.Math.Clamp(weight, 0f, 1f);
        float len = blended.Length;
        return len > 1e-6f ? blended * (magnitude / len) : direction;
    }
}
