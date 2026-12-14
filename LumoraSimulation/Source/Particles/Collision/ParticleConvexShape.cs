// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Lumora.Core.Math;
using Lumora.Core.Phos;

namespace Lumora.Simulation.Particles.Collision;

// hull as the planes its cut from in the shapes unscaled space. solid like the physics hulls so a ray starting inside
// gets no hit. immutable once built -xlinka
public sealed class ParticleConvexShape
{
    private readonly float3[] _normals;
    private readonly float[] _offsets;

    public float3 Min { get; }

    public float3 Max { get; }

    public int PlaneCount => _normals.Length;

    private ParticleConvexShape(float3[] normals, float[] offsets, float3 min, float3 max)
    {
        _normals = normals;
        _offsets = offsets;
        Min = min;
        Max = max;
    }

    // a cloud with no volume, flat or a line, gets the thin box round it, same fallback as the physics hull. null for no points
    public static ParticleConvexShape? FromPoints(List<float3> points)
    {
        if (points.Count == 0)
            return null;
        var hull = new List<float3>();
        var indices = new List<int>();
        var result = ConvexHullSolver.Solve(points, 0f, hull, indices);
        var min = points[0];
        var max = points[0];
        for (int i = 1; i < points.Count; i++)
        {
            min = ParticleBoundsTree.Min(min, points[i]);
            max = ParticleBoundsTree.Max(max, points[i]);
        }
        if (result != ConvexHullSolver.Result.Volume || hull.Count < 4 || indices.Count < 12)
            return Box(min, max, 0.001f);

        var normals = new List<float3>();
        var offsets = new List<float>();
        var size = max - min;
        float tolerance = 1e-5f * MathF.Max(size.x, MathF.Max(size.y, size.z));
        for (int i = 0; i + 2 < indices.Count; i += 3)
        {
            var a = hull[indices[i]];
            var n = float3.Cross(hull[indices[i + 1]] - a, hull[indices[i + 2]] - a);
            float length = n.Length;
            if (!(length > 0f))
                continue;
            n /= length;
            float d = float3.Dot(n, a);
            bool seen = false;
            for (int k = 0; k < normals.Count; k++)
            {
                if (float3.Dot(normals[k], n) > 1f - 1e-5f && MathF.Abs(offsets[k] - d) <= tolerance)
                {
                    seen = true;
                    break;
                }
            }
            if (seen)
                continue;
            normals.Add(n);
            offsets.Add(d);
        }
        if (normals.Count < 4)
            return Box(min, max, 0.001f);
        return new ParticleConvexShape(normals.ToArray(), offsets.ToArray(), min, max);
    }

    // a box, thickened to at least minThickness on a flat axis
    public static ParticleConvexShape Box(float3 min, float3 max, float minThickness)
    {
        var centre = (min + max) * 0.5f;
        var half = (max - min) * 0.5f;
        float least = minThickness * 0.5f;
        half = new float3(MathF.Max(half.x, least), MathF.Max(half.y, least), MathF.Max(half.z, least));
        min = centre - half;
        max = centre + half;
        var normals = new[] { float3.Right, float3.Left, float3.Up, float3.Down, float3.Forward, float3.Backward };
        var offsets = new[] { max.x, -min.x, max.y, -min.y, max.z, -min.z };
        return new ParticleConvexShape(normals, offsets, min, max);
    }

    // inside by at most skin, gives the nearest faces normal and the point on it under origin
    public bool Skin(in float3 origin, float skin, out float3 normal, out float3 point)
    {
        normal = float3.Up;
        point = origin;
        float nearest = float.NegativeInfinity;
        int face = -1;
        var normals = _normals;
        var offsets = _offsets;
        for (int i = 0; i < normals.Length; i++)
        {
            var n = normals[i];
            float distance = n.x * origin.x + n.y * origin.y + n.z * origin.z - offsets[i];
            if (distance >= 0f)
                return false;
            if (distance > nearest)
            {
                nearest = distance;
                face = i;
            }
        }
        if (face < 0 || -nearest > skin)
            return false;
        normal = normals[face];
        point = origin - normal * nearest;
        return true;
    }

    // direction any length, t along it. normal is unit, out of the face it came in through
    public bool Raycast(in float3 origin, in float3 direction, float maxT, out float t, out float3 normal)
    {
        t = 0f;
        normal = float3.Up;
        float enter = 0f;
        float exit = maxT;
        int through = -1;
        bool outside = false;
        var normals = _normals;
        var offsets = _offsets;
        for (int i = 0; i < normals.Length; i++)
        {
            var n = normals[i];
            float distance = n.x * origin.x + n.y * origin.y + n.z * origin.z - offsets[i];
            float rate = n.x * direction.x + n.y * direction.y + n.z * direction.z;
            if (distance >= 0f)
                outside = true;
            if (rate == 0f)
            {
                if (distance >= 0f)
                    return false;
                continue;
            }
            float at = -distance / rate;
            if (rate < 0f)
            {
                if (at > enter || through < 0 && at >= enter)
                {
                    enter = at;
                    through = i;
                }
            }
            else if (at < exit)
            {
                exit = at;
            }
            // only touching an edge or a corner is no hit
            if (enter >= exit)
                return false;
        }
        if (!outside || through < 0)
            return false;
        t = enter;
        normal = normals[through];
        return true;
    }
}
