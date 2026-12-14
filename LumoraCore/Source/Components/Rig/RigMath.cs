// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Lumora.Core.Math;

namespace Lumora.Core.Components.Rig;

// floatQ.LookRotation returns the inverse; Look builds rotation from columns.
internal static class RigMath
{
    public const float Deg = MathF.PI / 180f;

    public static floatQ FromTo(float3 from, float3 to)
    {
        float lf = from.Length, lt = to.Length;
        if (lf < 1e-9f || lt < 1e-9f)
            return floatQ.Identity;
        from /= lf;
        to /= lt;
        float d = System.Math.Clamp(float3.Dot(from, to), -1f, 1f);
        if (d > 0.9999999f)
            return floatQ.Identity;
        if (d < -0.9999999f)
        {
            var side = MathF.Abs(from.x) < 0.9f ? new float3(1f, 0f, 0f) : new float3(0f, 1f, 0f);
            return floatQ.AxisAngle(float3.Cross(from, side).Normalized, MathF.PI);
        }
        var c = float3.Cross(from, to);
        return new floatQ(c.x, c.y, c.z, 1f + d).Normalized;
    }

    // to * from^-1, the turn that takes one rotation onto another
    public static floatQ Between(floatQ from, floatQ to) => (to * from.Inverse).Normalized;

    public static floatQ Nlerp(floatQ a, floatQ b, float t)
    {
        if (t <= 0f)
            return a;
        if (t >= 1f)
            return b.Normalized;
        if (floatQ.Dot(a, b) < 0f)
            b = new floatQ(-b.x, -b.y, -b.z, -b.w);
        return new floatQ(a.x + (b.x - a.x) * t, a.y + (b.y - a.y) * t, a.z + (b.z - a.z) * t, a.w + (b.w - a.w) * t).Normalized;
    }

    public static floatQ Slerp(floatQ a, floatQ b, float t)
    {
        if (t <= 0f)
            return a;
        if (t >= 1f)
            return b;
        return floatQ.Slerp(a, b, t).Normalized;
    }

    // degrees
    public static float Angle(floatQ a, floatQ b)
    {
        float d = MathF.Min(MathF.Abs(floatQ.Dot(a.Normalized, b.Normalized)), 1f);
        return 2f * MathF.Acos(d) / Deg;
    }

    // degrees
    public static float Angle(float3 a, float3 b)
    {
        float l = MathF.Sqrt(a.LengthSquared * b.LengthSquared);
        if (l < 1e-15f)
            return 0f;
        return MathF.Acos(System.Math.Clamp(float3.Dot(a, b) / l, -1f, 1f)) / Deg;
    }

    // turns a toward b by at most maxDegrees
    public static floatQ RotateTowards(floatQ a, floatQ b, float maxDegrees)
    {
        float angle = Angle(a, b);
        if (angle < 1e-6f)
            return b;
        return Slerp(a, b, MathF.Min(1f, maxDegrees / angle));
    }

    // +Z on forward, +Y toward up
    public static floatQ Look(float3 forward, float3 up)
    {
        float fl = forward.Length;
        if (fl < 1e-9f)
            return floatQ.Identity;
        var f = forward / fl;
        var r = float3.Cross(up, f);
        if (r.LengthSquared < 1e-12f)
            return FromTo(new float3(0f, 0f, 1f), f);
        r = r.Normalized;
        var u = float3.Cross(f, r);
        float m00 = r.x, m01 = u.x, m02 = f.x;
        float m10 = r.y, m11 = u.y, m12 = f.y;
        float m20 = r.z, m21 = u.z, m22 = f.z;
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

    // the part of tangent square to normal, unit length. normal goes unit too
    public static float3 Square(ref float3 normal, float3 tangent)
    {
        normal = normal.LengthSquared > 1e-18f ? normal.Normalized : new float3(0f, 1f, 0f);
        var t = tangent - normal * float3.Dot(tangent, normal);
        if (t.LengthSquared < 1e-18f)
        {
            t = float3.Cross(normal, MathF.Abs(normal.x) < 0.9f ? new float3(1f, 0f, 0f) : new float3(0f, 1f, 0f));
        }
        return t.Normalized;
    }

    public static float3 OnPlane(float3 v, float3 normal)
    {
        float l = normal.LengthSquared;
        if (l < 1e-18f)
            return v;
        return v - normal * (float3.Dot(v, normal) / l);
    }

    public static float3 PointOnPlane(float3 point, float3 planePoint, float3 normal) => planePoint + OnPlane(point - planePoint, normal);

    // turns a toward b, length eased too
    public static float3 Slerp(float3 a, float3 b, float t)
    {
        if (t <= 0f)
            return a;
        if (t >= 1f)
            return b;
        float la = a.Length, lb = b.Length;
        if (la < 1e-9f || lb < 1e-9f)
            return float3.Lerp(a, b, t);
        var turn = FromTo(a, b);
        var part = floatQ.Slerp(floatQ.Identity, turn, t);
        return (part * (a / la)) * (la + (lb - la) * t);
    }

    // imported rigs keep their axes in a mirrored frame and pick a bones second axis by shuffling its components
    // there, so the shuffle happens there too or the pick drifts off the one the rig was set up with -xlinka
    public static float3 Shuffled(float3 axis)
    {
        var m = new float3(-axis.x, axis.y, axis.z);
        var s = new float3(m.y, m.z, m.x);
        return new float3(-s.x, s.y, s.z);
    }

    public static float Clamp01(float v) => v < 0f ? 0f : v > 1f ? 1f : v;

    public static bool Bad(float3 v) => float.IsNaN(v.x) || float.IsNaN(v.y) || float.IsNaN(v.z);

    public static bool Bad(floatQ q) => float.IsNaN(q.x) || float.IsNaN(q.y) || float.IsNaN(q.z) || float.IsNaN(q.w) || q.LengthSquared < 1e-12f;
}
