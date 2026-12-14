// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Lumora.Core.Math;

namespace Lumora.Core.Phos;

// walk neighbours from the seed to keep one closed horizon, independent float plane tests can punch a second bloody hole - xlinka
// epsilon scales with the point clouds extent - xlinka
public static class ConvexHullSolver
{
    public enum Result
    {
        // no points, or every point in the same place
        Empty,

        // all points on one line, no surface, nothing emitted
        Collinear,

        // all points on one plane, the 2D hull is emitted as a single-sided fan
        Planar,

        Volume
    }

    private const int MaxIterations = 500000;

    // planes in doubles. a thin face's float normal can tilt by more than epsilon, a point lying on a flat side then
    // reads as outside one face and inside its neighbour, the cap over it comes out flipped and every point the next
    // rounds hand to that cap is thrown away - xlinka
    private sealed class Face
    {
        public int A;
        public int B;
        public int C;
        public double NormalX, NormalY, NormalZ;
        public double Offset;
        public bool Dead;
        public int Mark;
        public List<int>? Outside;
        public int Farthest = -1;
        public float FarthestDistance;

        public float DistanceTo(float3 p) => (float)(NormalX * p.x + NormalY * p.y + NormalZ * p.z - Offset);
    }

    // Reuse per-thread hull scratch to avoid per-frame allocations; release oversized one-off buffers beyond KeepScratchPoints. - xlinka
    private const int KeepScratchPoints = 1024;

    private sealed class Scratch
    {
        public readonly HashSet<(long, long, long)> Seen = new();
        public readonly List<float3> Thinned = new();
        public readonly Dictionary<long, Face> EdgeOwner = new();
        public readonly List<Face> Faces = new();
        public readonly Stack<Face> Spare = new();
        public readonly Stack<Face> Pending = new();
        public readonly Stack<Face> Walk = new();
        public readonly List<Face> Visible = new();
        public readonly List<int> Orphans = new();
        public readonly List<long> Horizon = new();
        public bool[] OnHull = Array.Empty<bool>();
        public int[] Remap = Array.Empty<int>();

        public void Reset()
        {
            Seen.Clear();
            Thinned.Clear();
            EdgeOwner.Clear();
            foreach (var face in Faces)
                Spare.Push(face);
            Faces.Clear();
            Pending.Clear();
            Walk.Clear();
            Visible.Clear();
            Orphans.Clear();
            Horizon.Clear();
        }

        public Face Take(int a, int b, int c)
        {
            Face face;
            if (Spare.Count > 0)
            {
                face = Spare.Pop();
                face.NormalX = face.NormalY = face.NormalZ = 0;
                face.Offset = 0;
                face.Dead = false;
                face.Mark = 0;
                face.Outside?.Clear();
                face.Farthest = -1;
                face.FarthestDistance = 0f;
            }
            else
            {
                face = new Face();
            }
            face.A = a;
            face.B = b;
            face.C = c;
            return face;
        }

        public bool[] OnHullFor(int count)
        {
            if (OnHull.Length < count)
                OnHull = new bool[count];
            else
                Array.Clear(OnHull, 0, count);
            return OnHull;
        }

        public int[] RemapFor(int count)
        {
            if (Remap.Length < count)
                Remap = new int[count];
            Array.Fill(Remap, -1, 0, count);
            return Remap;
        }
    }

    [ThreadStatic] private static Scratch? _scratch;

    // minPointDistance = cell-based thinning, no exact separation. 0 or less picks a tolerance from the cloud size
    // hullIndices = into hullPoints, counter-clockwise from outside, right-hand normal points out
    public static Result Solve(IReadOnlyList<float3> input, float minPointDistance, List<float3> hullPoints, List<int> hullIndices)
    {
        hullPoints.Clear();
        hullIndices.Clear();

        if (input == null || input.Count == 0)
            return Result.Empty;

        var scratch = _scratch ??= new Scratch();
        scratch.Reset();
        try
        {
            return Solve(scratch, input, minPointDistance, hullPoints, hullIndices);
        }
        finally
        {
            if (input.Count > KeepScratchPoints)
                _scratch = null;
        }
    }

    private static Result Solve(Scratch scratch, IReadOnlyList<float3> input, float minPointDistance, List<float3> hullPoints, List<int> hullIndices)
    {

        float3 min = input[0];
        float3 max = input[0];
        for (int i = 1; i < input.Count; i++)
        {
            float3 p = input[i];
            min = new float3(System.Math.Min(min.x, p.x), System.Math.Min(min.y, p.y), System.Math.Min(min.z, p.z));
            max = new float3(System.Math.Max(max.x, p.x), System.Math.Max(max.y, p.y), System.Math.Max(max.z, p.z));
        }

        float3 size = max - min;
        float extent = System.Math.Max(size.x, System.Math.Max(size.y, size.z));
        if (extent <= 1e-9f)
            return Result.Empty;

        float epsilon = System.Math.Max(extent * 1e-5f, 1e-9f);
        List<float3> points = Thin(input, minPointDistance > 0f ? minPointDistance : extent * 1e-6f, scratch.Seen, scratch.Thinned);
        if (points.Count < 4)
            return SolvePlanarOrLess(points, epsilon, hullPoints, hullIndices);

        if (!FindInitialSimplex(points, epsilon, out int i0, out int i1, out int i2, out int i3, out Result degenerate))
        {
            return degenerate == Result.Planar
                ? SolvePlanarOrLess(points, epsilon, hullPoints, hullIndices)
                : degenerate;
        }

        var edgeOwner = scratch.EdgeOwner;
        var faces = scratch.Faces;
        edgeOwner.EnsureCapacity(points.Count * 6);
        faces.EnsureCapacity(points.Count * 2);
        AddFace(faces, edgeOwner, MakeFace(scratch, points, i0, i1, i2, i3));
        AddFace(faces, edgeOwner, MakeFace(scratch, points, i0, i1, i3, i2));
        AddFace(faces, edgeOwner, MakeFace(scratch, points, i0, i2, i3, i1));
        AddFace(faces, edgeOwner, MakeFace(scratch, points, i1, i2, i3, i0));

        var onHull = scratch.OnHullFor(points.Count);
        onHull[i0] = onHull[i1] = onHull[i2] = onHull[i3] = true;

        // only full sweep of the cloud, every outside point gets parked on one face and after this only those lists get touched
        for (int i = 0; i < points.Count; i++)
        {
            if (!onHull[i])
                AssignToFace(points, faces, i, epsilon);
        }

        var pending = scratch.Pending;
        foreach (var face in faces)
        {
            if (face.Farthest >= 0)
                pending.Push(face);
        }

        var visible = scratch.Visible;
        var walk = scratch.Walk;
        var orphans = scratch.Orphans;
        var horizon = scratch.Horizon;
        int mark = 0;
        int iterations = 0;

        while (pending.Count > 0)
        {
            if (++iterations > MaxIterations)
                break;

            Face seed = pending.Pop();
            if (seed.Dead || seed.Farthest < 0)
                continue;

            int apex = seed.Farthest;
            if (onHull[apex])
            {
                // already stitched in by an earlier round, re-adding lays a second cap over the region it closed
                seed.Outside?.Remove(apex);
                Rescore(points, seed);
                if (seed.Farthest >= 0)
                    pending.Push(seed);
                continue;
            }

            float3 apexPoint = points[apex];

            mark++;
            visible.Clear();
            walk.Clear();
            seed.Mark = mark;
            walk.Push(seed);
            while (walk.Count > 0)
            {
                Face face = walk.Pop();
                visible.Add(face);
                PushVisibleNeighbour(edgeOwner, walk, face.B, face.A, apexPoint, epsilon, mark);
                PushVisibleNeighbour(edgeOwner, walk, face.C, face.B, apexPoint, epsilon, mark);
                PushVisibleNeighbour(edgeOwner, walk, face.A, face.C, apexPoint, epsilon, mark);
            }

            // collect before anything is deleted, while the marks hold. edges already wound for the new face's outward side
            horizon.Clear();
            orphans.Clear();
            foreach (var face in visible)
            {
                CollectHorizon(edgeOwner, horizon, face.A, face.B, mark);
                CollectHorizon(edgeOwner, horizon, face.B, face.C, mark);
                CollectHorizon(edgeOwner, horizon, face.C, face.A, mark);
            }

            foreach (var face in visible)
            {
                face.Dead = true;
                RemoveEdges(edgeOwner, face);
                if (face.Outside == null)
                    continue;
                foreach (int p in face.Outside)
                {
                    if (p != apex && !onHull[p])
                        orphans.Add(p);
                }
                face.Outside.Clear();
            }

            onHull[apex] = true;
            int firstNew = faces.Count;
            foreach (long edge in horizon)
            {
                int u = (int)(edge >> 32);
                int v = (int)(edge & 0xFFFFFFFFL);
                Face? face = TryMakeFace(scratch, points, u, v, apex);
                if (face != null)
                    AddFace(faces, edgeOwner, face);
            }

            // a point outside a deleted face can only be outside one of its replacements, so search from firstNew
            for (int i = 0; i < orphans.Count; i++)
                AssignToFace(points, faces, orphans[i], epsilon, firstNew);

            for (int i = firstNew; i < faces.Count; i++)
            {
                if (faces[i].Farthest >= 0)
                    pending.Push(faces[i]);
            }
        }

        // only points on a live face reach the output
        var remap = scratch.RemapFor(points.Count);

        foreach (var face in faces)
        {
            if (face.Dead)
                continue;
            hullIndices.Add(Remap(points, remap, hullPoints, face.A));
            hullIndices.Add(Remap(points, remap, hullPoints, face.B));
            hullIndices.Add(Remap(points, remap, hullPoints, face.C));
        }

        if (hullIndices.Count == 0)
        {
            hullPoints.Clear();
            return Result.Empty;
        }

        return Result.Volume;
    }

    private static long Key(int a, int b) => ((long)a << 32) | (uint)b;

    private static void AddFace(List<Face> faces, Dictionary<long, Face> edgeOwner, Face face)
    {
        faces.Add(face);
        edgeOwner[Key(face.A, face.B)] = face;
        edgeOwner[Key(face.B, face.C)] = face;
        edgeOwner[Key(face.C, face.A)] = face;
    }

    private static void RemoveEdges(Dictionary<long, Face> edgeOwner, Face face)
    {
        // only drop entries this face still owns, a replacement may already hold the edge and removing it orphans the new face
        TryRemoveEdge(edgeOwner, Key(face.A, face.B), face);
        TryRemoveEdge(edgeOwner, Key(face.B, face.C), face);
        TryRemoveEdge(edgeOwner, Key(face.C, face.A), face);
    }

    private static void TryRemoveEdge(Dictionary<long, Face> edgeOwner, long key, Face face)
    {
        if (edgeOwner.TryGetValue(key, out Face? owner) && ReferenceEquals(owner, face))
            edgeOwner.Remove(key);
    }

    // a neighbour the apex lies on goes too. left standing, the new face along their shared edge sits in its plane and
    // folds over when the apex is past that edge, the hull stops being convex and later rounds lose points that are
    // still outside it - xlinka
    private static void PushVisibleNeighbour(Dictionary<long, Face> edgeOwner, Stack<Face> walk, int u, int v, float3 apex, float epsilon, int mark)
    {
        if (!edgeOwner.TryGetValue(Key(u, v), out Face? neighbour))
            return;
        if (neighbour.Dead || neighbour.Mark == mark)
            return;
        if (neighbour.DistanceTo(apex) <= -epsilon)
            return;

        neighbour.Mark = mark;
        walk.Push(neighbour);
    }

    private static void CollectHorizon(Dictionary<long, Face> edgeOwner, List<long> horizon, int a, int b, int mark)
    {
        bool neighbourVisible = edgeOwner.TryGetValue(Key(b, a), out Face? neighbour)
            && !neighbour.Dead
            && neighbour.Mark == mark;
        if (!neighbourVisible)
            horizon.Add(Key(a, b));
    }

    private static int Remap(List<float3> points, int[] remap, List<float3> hullPoints, int index)
    {
        if (remap[index] < 0)
        {
            remap[index] = hullPoints.Count;
            hullPoints.Add(points[index]);
        }
        return remap[index];
    }

    private static Face MakeFace(Scratch scratch, List<float3> points, int a, int b, int c, int interior)
    {
        var face = scratch.Take(a, b, c);
        ComputeFacePlane(points, face);
        if (face.DistanceTo(points[interior]) > 0f)
        {
            // reference point landed outside so the windings inverted, swap two corners and re-plane
            (face.B, face.C) = (face.C, face.B);
            ComputeFacePlane(points, face);
        }
        return face;
    }

    // null only for exactly zero area, apex on the edge, no plane. reject anything wider and it leaves a real hole
    // and breaks the walk across it
    private static Face? TryMakeFace(Scratch scratch, List<float3> points, int a, int b, int c)
    {
        float3 n = float3.Cross(points[b] - points[a], points[c] - points[a]);
        if (n.LengthSquared <= 0f)
            return null;

        var face = scratch.Take(a, b, c);
        ComputeFacePlane(points, face);
        return face;
    }

    private static void ComputeFacePlane(List<float3> points, Face face)
    {
        float3 a = points[face.A], b = points[face.B], c = points[face.C];
        double ux = (double)b.x - a.x, uy = (double)b.y - a.y, uz = (double)b.z - a.z;
        double vx = (double)c.x - a.x, vy = (double)c.y - a.y, vz = (double)c.z - a.z;
        double nx = uy * vz - uz * vy, ny = uz * vx - ux * vz, nz = ux * vy - uy * vx;
        double length = System.Math.Sqrt(nx * nx + ny * ny + nz * nz);
        if (length > 0)
        {
            nx /= length;
            ny /= length;
            nz /= length;
        }
        face.NormalX = nx;
        face.NormalY = ny;
        face.NormalZ = nz;
        face.Offset = nx * a.x + ny * a.y + nz * a.z;
    }

    private static void AssignToFace(List<float3> points, List<Face> faces, int point, float epsilon, int startIndex = 0)
    {
        float3 p = points[point];
        Face? best = null;
        float bestDistance = epsilon;

        for (int i = startIndex; i < faces.Count; i++)
        {
            Face face = faces[i];
            if (face.Dead)
                continue;
            float d = face.DistanceTo(p);
            if (d > bestDistance)
            {
                bestDistance = d;
                best = face;
            }
        }

        if (best == null)
            return;

        (best.Outside ??= new List<int>()).Add(point);
        if (best.Farthest < 0 || bestDistance > best.FarthestDistance)
        {
            best.Farthest = point;
            best.FarthestDistance = bestDistance;
        }
    }

    private static void Rescore(List<float3> points, Face face)
    {
        face.Farthest = -1;
        face.FarthestDistance = 0f;
        if (face.Outside == null)
            return;

        foreach (int p in face.Outside)
        {
            float d = face.DistanceTo(points[p]);
            if (face.Farthest < 0 || d > face.FarthestDistance)
            {
                face.Farthest = p;
                face.FarthestDistance = d;
            }
        }
    }

    private static bool FindInitialSimplex(List<float3> points, float epsilon, out int i0, out int i1, out int i2, out int i3, out Result degenerate)
    {
        i0 = i1 = i2 = i3 = -1;
        degenerate = Result.Empty;

        Span<int> extremes = stackalloc int[6];
        for (int axis = 0; axis < 3; axis++)
        {
            int minIndex = 0;
            int maxIndex = 0;
            for (int i = 1; i < points.Count; i++)
            {
                if (points[i][axis] < points[minIndex][axis]) minIndex = i;
                if (points[i][axis] > points[maxIndex][axis]) maxIndex = i;
            }
            extremes[axis * 2] = minIndex;
            extremes[axis * 2 + 1] = maxIndex;
        }

        float best = 0f;
        for (int a = 0; a < 6; a++)
        {
            for (int b = a + 1; b < 6; b++)
            {
                float d = (points[extremes[a]] - points[extremes[b]]).LengthSquared;
                if (d > best)
                {
                    best = d;
                    i0 = extremes[a];
                    i1 = extremes[b];
                }
            }
        }

        if (i0 < 0 || MathF.Sqrt(best) <= epsilon)
        {
            degenerate = Result.Empty;
            return false;
        }

        float3 p0 = points[i0];
        float3 lineDir = (points[i1] - p0).Normalized;
        best = 0f;
        for (int i = 0; i < points.Count; i++)
        {
            float d = float3.Cross(points[i] - p0, lineDir).Length;
            if (d > best)
            {
                best = d;
                i2 = i;
            }
        }

        if (i2 < 0 || best <= epsilon)
        {
            degenerate = Result.Collinear;
            return false;
        }

        float3 planeNormal = float3.Cross(points[i1] - p0, points[i2] - p0).Normalized;
        best = 0f;
        for (int i = 0; i < points.Count; i++)
        {
            float d = System.Math.Abs(float3.Dot(points[i] - p0, planeNormal));
            if (d > best)
            {
                best = d;
                i3 = i;
            }
        }

        if (i3 < 0 || best <= epsilon)
        {
            degenerate = Result.Planar;
            return false;
        }

        return true;
    }

    // Test scaled points against a fixed metre tolerance, not cloud-relative epsilon, so thin scaled hulls are rejected before the physics engine sees them. - xlinka
    public static bool Spans(IReadOnlyList<float3> points, int count, float3 scale, float floor)
    {
        count = System.Math.Min(count, points.Count);
        if (count < 4)
            return false;

        Span<int> extremes = stackalloc int[6];
        for (int axis = 0; axis < 3; axis++)
        {
            int minIndex = 0;
            int maxIndex = 0;
            float min = (points[0] * scale)[axis];
            float max = min;
            for (int i = 1; i < count; i++)
            {
                float v = (points[i] * scale)[axis];
                if (!float.IsFinite(v))
                    return false;
                if (v < min) { min = v; minIndex = i; }
                if (v > max) { max = v; maxIndex = i; }
            }
            // a slot squashed on one axis shows up here exactly, the tilted plane below can read it up to twice as thick
            if (!float.IsFinite(min) || max - min < floor)
                return false;
            extremes[axis * 2] = minIndex;
            extremes[axis * 2 + 1] = maxIndex;
        }

        int i0 = -1;
        int i1 = -1;
        float best = 0f;
        for (int a = 0; a < 6; a++)
        {
            for (int b = a + 1; b < 6; b++)
            {
                float d = (points[extremes[a]] * scale - points[extremes[b]] * scale).LengthSquared;
                if (d > best)
                {
                    best = d;
                    i0 = extremes[a];
                    i1 = extremes[b];
                }
            }
        }
        if (i0 < 0 || MathF.Sqrt(best) < floor)
            return false;

        float3 p0 = points[i0] * scale;
        float3 p1 = points[i1] * scale;
        float3 lineDir = (p1 - p0).Normalized;
        int i2 = -1;
        best = 0f;
        for (int i = 0; i < count; i++)
        {
            float d = float3.Cross(points[i] * scale - p0, lineDir).Length;
            if (d > best)
            {
                best = d;
                i2 = i;
            }
        }
        if (i2 < 0 || best < floor)
            return false;

        float3 normal = float3.Cross(p1 - p0, points[i2] * scale - p0).Normalized;
        float below = 0f;
        float above = 0f;
        for (int i = 0; i < count; i++)
        {
            float d = float3.Dot(points[i] * scale - p0, normal);
            if (d < below) below = d;
            if (d > above) above = d;
        }
        return above - below >= floor;
    }

    // one point per grid cell, kills exact duplicates and thins dense clusters. points in adjacent cells can still be
    // closer than the cell size, its cost control not a separation guarantee
    private static List<float3> Thin(IReadOnlyList<float3> input, float cellSize, HashSet<(long, long, long)> seen, List<float3> result)
    {
        result.EnsureCapacity(input.Count);
        float inv = 1f / System.Math.Max(cellSize, 1e-9f);

        for (int i = 0; i < input.Count; i++)
        {
            float3 p = input[i];
            var key = (
                (long)MathF.Round(p.x * inv),
                (long)MathF.Round(p.y * inv),
                (long)MathF.Round(p.z * inv));
            if (seen.Add(key))
                result.Add(p);
        }

        return result;
    }

    // flat or near-flat input gets a 2D hull in the clouds plane as one fan. no volume, a collider from it is a sheet
    private static Result SolvePlanarOrLess(List<float3> points, float epsilon, List<float3> hullPoints, List<int> hullIndices)
    {
        if (points.Count < 3)
            return points.Count == 0 ? Result.Empty : Result.Collinear;

        // plane basis from the two directions with the most spread
        float3 origin = points[0];
        float3 axisU = float3.Zero;
        float best = 0f;
        for (int i = 1; i < points.Count; i++)
        {
            float d = (points[i] - origin).LengthSquared;
            if (d > best)
            {
                best = d;
                axisU = points[i] - origin;
            }
        }
        if (best <= epsilon * epsilon)
            return Result.Empty;
        axisU = axisU.Normalized;

        float3 normal = float3.Zero;
        best = 0f;
        for (int i = 1; i < points.Count; i++)
        {
            float3 n = float3.Cross(axisU, points[i] - origin);
            float len = n.Length;
            if (len > best)
            {
                best = len;
                normal = n;
            }
        }
        if (best <= epsilon)
            return Result.Collinear;
        normal = normal.Normalized;
        float3 axisV = float3.Cross(normal, axisU);

        int count = points.Count;
        var order = new int[count];
        var u = new float[count];
        var v = new float[count];
        for (int i = 0; i < count; i++)
        {
            float3 rel = points[i] - origin;
            u[i] = float3.Dot(rel, axisU);
            v[i] = float3.Dot(rel, axisV);
            order[i] = i;
        }

        Array.Sort(order, (a, b) => u[a] != u[b] ? u[a].CompareTo(u[b]) : v[a].CompareTo(v[b]));

        // monotone chain, lower hull left to right then upper hull back
        var chain = new int[count * 2];
        int k = 0;
        for (int i = 0; i < count; i++)
        {
            int p = order[i];
            while (k >= 2 && Cross2(u, v, chain[k - 2], chain[k - 1], p) <= 0f) k--;
            chain[k++] = p;
        }
        int lower = k + 1;
        for (int i = count - 2; i >= 0; i--)
        {
            int p = order[i];
            while (k >= lower && Cross2(u, v, chain[k - 2], chain[k - 1], p) <= 0f) k--;
            chain[k++] = p;
        }
        k--; // the start point gets written twice

        if (k < 3)
            return Result.Collinear;

        for (int i = 0; i < k; i++)
            hullPoints.Add(points[chain[i]]);

        for (int i = 1; i < k - 1; i++)
        {
            hullIndices.Add(0);
            hullIndices.Add(i);
            hullIndices.Add(i + 1);
        }

        return Result.Planar;
    }

    private static float Cross2(float[] u, float[] v, int a, int b, int c)
    {
        return (u[b] - u[a]) * (v[c] - v[a]) - (v[b] - v[a]) * (u[c] - u[a]);
    }
}
