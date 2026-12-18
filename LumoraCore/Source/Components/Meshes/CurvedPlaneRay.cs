// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Lumora.Core.Math;

namespace Lumora.Core.Components.Meshes;

// hit the curved mesh not the flat z=0 plane or the laser lands off the curve. curvature 0.5 = 90 degree arc
// same numbers as CurvedPlaneMesh.BuildPlane so the hit lands on the drawn verts -xlinka
internal static class CurvedPlaneRay
{
    private const float Flat = 0.01f;

    // everything in the mesh slots space. local.x stays unrolled, arc length from the centre scaled so the full width
    // spans [-w/2, w/2]
    public static bool TryHit(in float2 size, float curvature, in float3 origin, in float3 direction, out float2 local, out float3 point)
    {
        curvature = System.Math.Clamp(curvature, 0f, 1f);
        if (curvature < Flat)
            return TryHitFlat(origin, direction, out local, out point);
        local = default;
        point = default;

        float width = size.x;
        float radius = width * 0.5f;
        float totalAngle = MathF.PI * curvature;
        float startAngle = (MathF.PI - totalAngle) * 0.5f;
        float globalOffset = MathF.Sin(startAngle) * radius;
        float widthAdjust = 1f / MathF.Cos(startAngle);
        float rx = radius * widthAdjust;

        // points satisfy (x / rx)^2 + ((g - z) / r)^2 = 1, an ellipse in XZ centred at (0, g)
        float ox = origin.x / rx, oz = (globalOffset - origin.z) / radius;
        float dx = direction.x / rx, dz = -direction.z / radius;
        float a = dx * dx + dz * dz;
        float b = 2f * (ox * dx + oz * dz);
        float c = ox * ox + oz * oz - 1f;
        if (a < 1e-9f)
            return false;
        float disc = b * b - 4f * a * c;
        if (disc < 0f)
            return false;
        float sq = MathF.Sqrt(disc);

        // nearest root in front of the ray that lands on the drawn arc
        float tNear = (-b - sq) / (2f * a);
        float tFar = (-b + sq) / (2f * a);
        for (int i = 0; i < 2; i++)
        {
            float t = i == 0 ? tNear : tFar;
            if (t < 0f)
                continue;
            point = origin + direction * t;
            float px = point.x / rx;
            float pz = (globalOffset - point.z) / radius;
            // BuildPlane has x = -cos(angle) * rx, z = g - sin(angle) * r
            float angle = MathF.Atan2(pz, -px);
            if (angle < startAngle - 1e-4f || angle > startAngle + totalAngle + 1e-4f)
                continue;

            float u = (angle - startAngle) / totalAngle;
            local = new float2((u - 0.5f) * width, point.y);
            return true;
        }
        return false;
    }

    public static bool TryHitFlat(in float3 origin, in float3 direction, out float2 local, out float3 point)
    {
        local = default;
        point = default;
        if (MathF.Abs(direction.z) < 1e-6f)
            return false;

        float t = -origin.z / direction.z;
        if (t < 0f)
            return false;

        point = origin + direction * t;
        local = new float2(point.x, point.y);
        return true;
    }

    // how far the middle of the mesh sits behind its two edges
    public static float Depth(float width, float curvature)
        => curvature < Flat ? 0f : width * 0.5f * (1f - MathF.Sin((MathF.PI - MathF.PI * curvature) * 0.5f));

    // where an unrolled point sits on the mesh
    public static float3 PointAt(in float2 size, float curvature, in float2 local)
    {
        if (curvature < Flat || size.x <= 0f)
            return new float3(local.x, local.y, 0f);
        float radius = size.x * 0.5f;
        float totalAngle = MathF.PI * curvature;
        float startAngle = (MathF.PI - totalAngle) * 0.5f;
        float angle = startAngle + totalAngle * (local.x / size.x + 0.5f);
        return new float3(-MathF.Cos(angle) / MathF.Cos(startAngle) * radius, local.y, (MathF.Sin(startAngle) - MathF.Sin(angle)) * radius);
    }
}
