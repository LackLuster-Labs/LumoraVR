// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Lumora.Core.Math;

namespace Lumora.Core.Input;

// where the two eyes meet, head-local with -Z forward, metres at the wearer's scale
// a sender turns this into two eye rays that cross there and a viewer crosses them again, so everyone sees the eyes
// on the same point without a new stream - xlinka
public static class EyeFocus
{
    // half the gap between the eyes the rays are sent from, the same on every machine
    public const float HalfIpd = 0.0315f;
    public const float Near = 0.15f;
    public const float Far = 20f;
    // nothing along the gaze, the eyes rest here
    public const float Rest = 2f;

    // distance from between the eyes to where rays from each eye pass closest, 0 when they never meet in front
    public static float Converge(float3 left, float3 right, float half)
    {
        if (!float.IsFinite(left.LengthSquared) || !float.IsFinite(right.LengthSquared) || !float.IsFinite(half)
            || left.LengthSquared < 1e-8f || right.LengthSquared < 1e-8f || !(half > 0f))
            return 0f;
        left = left.Normalized;
        right = right.Normalized;
        var gap = new float3(-2f * half, 0f, 0f);
        // float dot products lose the tiny angle between eyes looking far away - xlinka
        double a = Dot(left, left);
        double b = Dot(left, right);
        double c = Dot(right, right);
        double d = Dot(left, gap);
        double e = Dot(right, gap);
        double denom = a * c - b * b;
        if (denom < 1e-9f)
            return 0f;
        float s = (float)((b * e - c * d) / denom);
        float t = (float)((a * e - b * d) / denom);
        if (!(s > 0f) || !(t > 0f))
            return 0f;
        var leftPoint = new float3(-half, 0f, 0f) + left * s;
        var rightPoint = new float3(half, 0f, 0f) + right * t;
        // skew rays dont give depth but leave room for the 10 bit gaze stream rounding - xlinka
        float tolerance = MathF.Max(half * 0.5f, MathF.Min(s, t) * 0.003f);
        if ((leftPoint - rightPoint).LengthSquared > tolerance * tolerance)
            return 0f;
        var meet = (leftPoint + rightPoint) * 0.5f;
        // in front of the face, not off to one side where two nearly parallel rays happen to cross
        var ahead = (left + right).Normalized;
        float along = float3.Dot(meet, ahead);
        return along > 0f && float.IsFinite(along) ? along : 0f;
    }

    private static double Dot(float3 a, float3 b) => (double)a.x * b.x + (double)a.y * b.y + (double)a.z * b.z;

    // a ray from origin along dir against a sphere, the near surface or -1. a sphere the ray starts in is someone
    // standing inside the viewer, not something to look at
    public static float HitSphere(float3 origin, float3 dir, float3 centre, float radius)
    {
        var to = centre - origin;
        if (to.LengthSquared <= radius * radius)
            return -1f;
        float along = float3.Dot(to, dir);
        if (along <= 0f)
            return -1f;
        float off = to.LengthSquared - along * along;
        float r2 = radius * radius;
        if (off > r2)
            return -1f;
        return along - MathF.Sqrt(r2 - off);
    }
}
