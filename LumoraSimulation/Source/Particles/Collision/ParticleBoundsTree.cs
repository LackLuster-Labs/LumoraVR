// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Lumora.Core.Math;

namespace Lumora.Simulation.Particles.Collision;

public struct ParticleBoundsNode
{
    public float3 Min;
    public float3 Max;

    // leaf = first slot in Order, Count > 0. inner = Count is 0, the left child is the next node, the right one is here
    public int Index;
    public int Count;
}

// box tree over item boxes. nodes are depth first, parent before children, so a refit is one backwards pass and the
// left child is never stored
// arrays are kept between builds, a rebuild every frame allocates nothing once grown -xlinka
public sealed class ParticleBoundsTree
{
    private const int Bins = 12;

    // past this the builder stops splitting, a leaf just gets fat
    private const int MaxDepth = 56;

    public ParticleBoundsNode[] Nodes = Array.Empty<ParticleBoundsNode>();
    public int NodeCount;

    // item index for each leaf slot
    public int[] Order = Array.Empty<int>();
    public int ItemCount;

    private float3[] _centroids = Array.Empty<float3>();
    private float3[] _mins = Array.Empty<float3>();
    private float3[] _maxs = Array.Empty<float3>();
    private int _leafSize = 1;

    private readonly int[] _binCounts = new int[Bins];
    private readonly float3[] _binMin = new float3[Bins];
    private readonly float3[] _binMax = new float3[Bins];
    private readonly float[] _leftArea = new float[Bins];
    private readonly int[] _leftCount = new int[Bins];

    public void Build(float3[] mins, float3[] maxs, int count, int leafSize)
    {
        ItemCount = count;
        NodeCount = 0;
        _leafSize = System.Math.Max(1, leafSize);
        if (Order.Length < count)
            Order = new int[System.Math.Max(count, Order.Length * 2)];
        if (_centroids.Length < count)
            _centroids = new float3[System.Math.Max(count, _centroids.Length * 2)];
        if (Nodes.Length < count * 2)
            Nodes = new ParticleBoundsNode[System.Math.Max(count * 2, Nodes.Length * 2)];
        if (count == 0)
            return;
        _mins = mins;
        _maxs = maxs;
        for (int i = 0; i < count; i++)
        {
            Order[i] = i;
            _centroids[i] = (mins[i] + maxs[i]) * 0.5f;
        }
        BuildNode(0, count, 0);
        _mins = Array.Empty<float3>();
        _maxs = Array.Empty<float3>();
    }

    // same items, same order, new boxes
    public void Refit(float3[] mins, float3[] maxs)
    {
        var nodes = Nodes;
        var order = Order;
        for (int n = NodeCount - 1; n >= 0; n--)
        {
            ref var node = ref nodes[n];
            if (node.Count > 0)
            {
                var lo = mins[order[node.Index]];
                var hi = maxs[order[node.Index]];
                for (int i = 1; i < node.Count; i++)
                {
                    int item = order[node.Index + i];
                    lo = Min(lo, mins[item]);
                    hi = Max(hi, maxs[item]);
                }
                node.Min = lo;
                node.Max = hi;
            }
            else
            {
                ref var left = ref nodes[n + 1];
                ref var right = ref nodes[node.Index];
                node.Min = Min(left.Min, right.Min);
                node.Max = Max(left.Max, right.Max);
            }
        }
    }

    private int BuildNode(int start, int end, int depth)
    {
        int index = NodeCount++;
        var order = Order;
        var lo = new float3(float.PositiveInfinity);
        var hi = new float3(float.NegativeInfinity);
        var clo = lo;
        var chi = hi;
        for (int i = start; i < end; i++)
        {
            int item = order[i];
            lo = Min(lo, _mins[item]);
            hi = Max(hi, _maxs[item]);
            var c = _centroids[item];
            clo = Min(clo, c);
            chi = Max(chi, c);
        }
        ref var node = ref Nodes[index];
        node.Min = lo;
        node.Max = hi;

        int count = end - start;
        if (count <= _leafSize || depth >= MaxDepth)
        {
            node.Index = start;
            node.Count = count;
            return index;
        }

        var spread = chi - clo;
        int axis = spread.x >= spread.y && spread.x >= spread.z ? 0 : spread.y >= spread.z ? 1 : 2;
        float extent = Axis(spread, axis);
        int mid = extent > 0f ? SplitByArea(start, end, axis, Axis(clo, axis), extent) : start + count / 2;
        if (mid <= start || mid >= end)
            mid = start + count / 2;

        BuildNode(start, mid, depth + 1);
        int right = BuildNode(mid, end, depth + 1);
        node.Index = right;
        node.Count = 0;
        return index;
    }

    // binned surface area split along one axis, items partitioned in place
    private int SplitByArea(int start, int end, int axis, float origin, float extent)
    {
        var order = Order;
        float scale = Bins / extent;
        for (int b = 0; b < Bins; b++)
        {
            _binCounts[b] = 0;
            _binMin[b] = new float3(float.PositiveInfinity);
            _binMax[b] = new float3(float.NegativeInfinity);
        }
        for (int i = start; i < end; i++)
        {
            int item = order[i];
            int b = BinOf(Axis(_centroids[item], axis), origin, scale);
            _binCounts[b]++;
            _binMin[b] = Min(_binMin[b], _mins[item]);
            _binMax[b] = Max(_binMax[b], _maxs[item]);
        }

        var lo = new float3(float.PositiveInfinity);
        var hi = new float3(float.NegativeInfinity);
        int running = 0;
        for (int b = 0; b < Bins - 1; b++)
        {
            running += _binCounts[b];
            if (_binCounts[b] > 0)
            {
                lo = Min(lo, _binMin[b]);
                hi = Max(hi, _binMax[b]);
            }
            _leftCount[b] = running;
            _leftArea[b] = running > 0 ? Area(lo, hi) : 0f;
        }

        float best = float.PositiveInfinity;
        int split = -1;
        lo = new float3(float.PositiveInfinity);
        hi = new float3(float.NegativeInfinity);
        running = 0;
        for (int b = Bins - 1; b > 0; b--)
        {
            running += _binCounts[b];
            if (_binCounts[b] > 0)
            {
                lo = Min(lo, _binMin[b]);
                hi = Max(hi, _binMax[b]);
            }
            int left = _leftCount[b - 1];
            if (left == 0 || running == 0)
                continue;
            float cost = _leftArea[b - 1] * left + Area(lo, hi) * running;
            if (cost < best)
            {
                best = cost;
                split = b;
            }
        }
        if (split < 0)
            return start;

        int write = start;
        for (int i = start; i < end; i++)
        {
            int item = order[i];
            if (BinOf(Axis(_centroids[item], axis), origin, scale) < split)
            {
                order[i] = order[write];
                order[write] = item;
                write++;
            }
        }
        return write;
    }

    private static int BinOf(float value, float origin, float scale)
    {
        int b = (int)((value - origin) * scale);
        return b < 0 ? 0 : b >= Bins ? Bins - 1 : b;
    }

    private static float Area(in float3 lo, in float3 hi)
    {
        var e = hi - lo;
        return e.x * e.y + e.y * e.z + e.z * e.x;
    }

    internal static float Axis(in float3 v, int axis) => axis == 0 ? v.x : axis == 1 ? v.y : v.z;

    internal static float3 Min(in float3 a, in float3 b)
        => new(a.x < b.x ? a.x : b.x, a.y < b.y ? a.y : b.y, a.z < b.z ? a.z : b.z);

    internal static float3 Max(in float3 a, in float3 b)
        => new(a.x > b.x ? a.x : b.x, a.y > b.y ? a.y : b.y, a.z > b.z ? a.z : b.z);

    // where the ray, inverse direction given, enters the box, -1 when it misses within maxT. a zero direction
    // component comes in as a huge inverse so a ray lying in a slab face still tests right
    internal static float Enter(in float3 origin, in float3 inverse, in float3 min, in float3 max, float maxT)
    {
        float t1 = (min.x - origin.x) * inverse.x;
        float t2 = (max.x - origin.x) * inverse.x;
        float near = t1 < t2 ? t1 : t2;
        float far = t1 < t2 ? t2 : t1;
        t1 = (min.y - origin.y) * inverse.y;
        t2 = (max.y - origin.y) * inverse.y;
        float n = t1 < t2 ? t1 : t2;
        float f = t1 < t2 ? t2 : t1;
        if (n > near) near = n;
        if (f < far) far = f;
        t1 = (min.z - origin.z) * inverse.z;
        t2 = (max.z - origin.z) * inverse.z;
        n = t1 < t2 ? t1 : t2;
        f = t1 < t2 ? t2 : t1;
        if (n > near) near = n;
        if (f < far) far = f;
        if (near < 0f) near = 0f;
        return near <= far && near <= maxT ? near : -1f;
    }

    internal static float3 Inverse(in float3 d)
        => new(InverseOf(d.x), InverseOf(d.y), InverseOf(d.z));

    private static float InverseOf(float v)
    {
        const float tiny = 1e-30f;
        if (v >= 0f && v < tiny) v = tiny;
        else if (v < 0f && v > -tiny) v = -tiny;
        return 1f / v;
    }
}
