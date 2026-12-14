// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;
using Lumora.Core.Components;
using Lumora.Core.Components.Meshes;
using Lumora.Core.Math;
using Lumora.Core.Phos;

namespace Lumora.Core.Physics;

public readonly struct ConvexSplitSettings
{
    // voxels across the whole mesh, more finds thinner parts and costs time
    public int Resolution { get; init; }
    // 0..1, share of the meshs volume a part's hull may hold that isnt the part before it gets cut again
    public float MaxConcavity { get; init; }
    public int MaxHulls { get; init; }
    public int MaxPointsPerHull { get; init; }
    // fraction of the mesh diagonal, a part smaller across than this is dropped
    public float SmallestPart { get; init; }
}

// how far a running split has got, written by the split and read by whoever shows it
public sealed class ConvexSplitProgress
{
    private float _fraction;

    public float Fraction => Volatile.Read(ref _fraction);

    internal void Report(float fraction) => Volatile.Write(ref _fraction, System.Math.Clamp(fraction, 0f, 1f));
}

public sealed class ConvexSplitResult
{
    public readonly List<float3[]> Hulls = new();
    public readonly List<float> Volumes = new();
    public float MeshVolume;
    public float HullVolume;
    public int Dropped;
    public double Seconds;
    public int PointCount
    {
        get
        {
            int total = 0;
            foreach (var hull in Hulls)
                total += hull.Length;
            return total;
        }
    }
}

public static class ConvexSplit
{
    // mesh a collider or renderer stands on as plain arrays, false if theres none yet
    public static bool TryCapture(Component? source, out float3[] positions, out int[] indices)
    {
        positions = Array.Empty<float3>();
        indices = Array.Empty<int>();
        var mesh = source switch
        {
            MeshCollider collider => ConvexHullPointSource.GetMesh(collider.Mesh.Target),
            _ => ConvexHullPointSource.GetMesh(ConvexHullPointSource.Resolve(source)),
        };
        if (mesh == null || mesh.VertexCount == 0)
            return false;

        int vertexCount = mesh.VertexCount;
        positions = new float3[vertexCount];
        Array.Copy(mesh.RawPositions, positions, vertexCount);

        var tris = new List<int>();
        foreach (var submesh in mesh.Submeshes)
        {
            if (submesh.Topology != PhosTopology.Triangles)
                continue;
            var raw = submesh.RawIndices;
            int count = submesh.IndexCount;
            for (int i = 0; i + 2 < count; i += 3)
            {
                int a = raw[i], b = raw[i + 1], c = raw[i + 2];
                if ((uint)a >= (uint)vertexCount || (uint)b >= (uint)vertexCount || (uint)c >= (uint)vertexCount)
                    continue;
                tris.Add(a);
                tris.Add(b);
                tris.Add(c);
            }
        }
        indices = tris.ToArray();
        return indices.Length >= 3;
    }

    public static Task<ConvexSplitResult> RunAsync(float3[] positions, int[] indices, ConvexSplitSettings settings,
        ConvexSplitProgress? progress, CancellationToken cancel)
        => Task.Run(() => Run(positions, indices, settings, progress, cancel), cancel);

    public static ConvexSplitResult Run(float3[] positions, int[] indices, ConvexSplitSettings settings,
        ConvexSplitProgress? progress, CancellationToken cancel)
    {
        var watch = Stopwatch.StartNew();
        var raw = ConvexDecomposer.Decompose(positions, indices, settings, progress, cancel);
        cancel.ThrowIfCancellationRequested();

        var result = new ConvexSplitResult { MeshVolume = MeshVolume(positions, indices) };
        float diagonal = Diagonal(positions);
        float smallest = System.Math.Max(settings.SmallestPart, 0f) * diagonal;
        int maxPoints = System.Math.Clamp(settings.MaxPointsPerHull, 4, 255);

        var hull = new List<float3>();
        var hullIndices = new List<int>();
        foreach (var part in raw)
        {
            cancel.ThrowIfCancellationRequested();
            if (part == null || part.Length < 4)
            {
                result.Dropped++;
                continue;
            }
            if (!SolveCapped(part, maxPoints, hull, hullIndices) || Diagonal(hull) < smallest)
            {
                result.Dropped++;
                continue;
            }
            result.Hulls.Add(hull.ToArray());
            float volume = Volume(hull, hullIndices);
            result.Volumes.Add(volume);
            result.HullVolume += volume;
        }

        result.Seconds = watch.Elapsed.TotalSeconds;
        return result;
    }

    // hull of the points kept to at most maxPoints, false for a part with no volume. the corner sticking out furthest
    // from the hull kept so far goes in next, so a capped hull stays as close to the whole one as its points allow
    // thinning on a grid would shrink a round part by a whole cell all over - xlinka
    public static bool SolveCapped(IReadOnlyList<float3> points, int maxPoints, List<float3> hull, List<int> hullIndices)
    {
        if (ConvexHullSolver.Solve(points, 0f, hull, hullIndices) != ConvexHullSolver.Result.Volume)
            return false;
        if (hull.Count <= maxPoints)
            return true;

        var corners = hull.ToArray();
        var taken = new bool[corners.Length];
        var kept = new List<float3>(maxPoints);
        Take(Furthest(corners, corners[0]));
        Take(Furthest(corners, kept[0]));
        Take(FurthestFromLine(corners, kept[0], kept[1]));
        var normal = float3.Cross(kept[1] - kept[0], kept[2] - kept[0]);
        int apex = 0;
        float reach = -1f;
        for (int i = 0; i < corners.Length; i++)
        {
            float d = MathF.Abs(float3.Dot(corners[i] - kept[0], normal));
            if (!taken[i] && d > reach)
            {
                reach = d;
                apex = i;
            }
        }
        Take(apex);

        var faceNormals = new List<float3>();
        var offsets = new List<float>();
        while (kept.Count < maxPoints)
        {
            if (ConvexHullSolver.Solve(kept, 0f, hull, hullIndices) != ConvexHullSolver.Result.Volume)
                break;
            faceNormals.Clear();
            offsets.Clear();
            for (int t = 0; t + 2 < hullIndices.Count; t += 3)
            {
                var a = hull[hullIndices[t]];
                var n = float3.Cross(hull[hullIndices[t + 1]] - a, hull[hullIndices[t + 2]] - a);
                float length = n.Length;
                if (length < 1e-12f)
                    continue;
                n /= length;
                faceNormals.Add(n);
                offsets.Add(float3.Dot(n, a));
            }
            int next = -1;
            float outside = 0f;
            for (int i = 0; i < corners.Length; i++)
            {
                if (taken[i])
                    continue;
                float most = float.MinValue;
                for (int f = 0; f < faceNormals.Count; f++)
                    most = MathF.Max(most, float3.Dot(faceNormals[f], corners[i]) - offsets[f]);
                if (most > outside)
                {
                    outside = most;
                    next = i;
                }
            }
            if (next < 0)
                break;
            Take(next);
        }
        return ConvexHullSolver.Solve(kept, 0f, hull, hullIndices) == ConvexHullSolver.Result.Volume;

        void Take(int index)
        {
            if (taken[index])
                return;
            taken[index] = true;
            kept.Add(corners[index]);
        }
    }

    private static int Furthest(float3[] points, float3 from)
    {
        int best = 0;
        float distance = -1f;
        for (int i = 0; i < points.Length; i++)
        {
            float d = (points[i] - from).LengthSquared;
            if (d > distance)
            {
                distance = d;
                best = i;
            }
        }
        return best;
    }

    private static int FurthestFromLine(float3[] points, float3 a, float3 b)
    {
        var direction = b - a;
        int best = 0;
        float distance = -1f;
        for (int i = 0; i < points.Length; i++)
        {
            float d = float3.Cross(points[i] - a, direction).LengthSquared;
            if (d > distance)
            {
                distance = d;
                best = i;
            }
        }
        return best;
    }

    public static float Volume(IReadOnlyList<float3> hull, IReadOnlyList<int> triangles)
    {
        double total = 0;
        for (int i = 0; i + 2 < triangles.Count; i += 3)
        {
            float3 a = hull[triangles[i]], b = hull[triangles[i + 1]], c = hull[triangles[i + 2]];
            total += float3.Dot(a, float3.Cross(b, c));
        }
        return (float)System.Math.Abs(total / 6.0);
    }

    // signed volume of a closed mesh, an open one gives a rough figure
    public static float MeshVolume(float3[] positions, int[] indices)
    {
        double total = 0;
        for (int i = 0; i + 2 < indices.Length; i += 3)
        {
            float3 a = positions[indices[i]], b = positions[indices[i + 1]], c = positions[indices[i + 2]];
            total += float3.Dot(a, float3.Cross(b, c));
        }
        return (float)System.Math.Abs(total / 6.0);
    }

    public static float Diagonal(IReadOnlyList<float3> points)
    {
        if (points.Count == 0)
            return 0f;
        float3 min = points[0], max = points[0];
        for (int i = 1; i < points.Count; i++)
        {
            float3 p = points[i];
            min = new float3(MathF.Min(min.x, p.x), MathF.Min(min.y, p.y), MathF.Min(min.z, p.z));
            max = new float3(MathF.Max(max.x, p.x), MathF.Max(max.y, p.y), MathF.Max(max.z, p.z));
        }
        return (max - min).Length;
    }
}
