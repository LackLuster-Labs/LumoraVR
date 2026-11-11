// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Lumora.Core.Math;

namespace Lumora.Simulation.Particles.Collision;

// Immutable triangles in unscaled mesh space; any thread may cast. Test both faces because imported winding varies. - xlinka
public sealed class ParticleTriangleTree
{
    private const int LeafSize = 4;

    // barycentric slack so a ray down a shared edge hits one of the two triangles, not the gap
    private const float EdgeSlack = 1e-6f;

    private readonly ParticleBoundsNode[] _nodes;
    private readonly int _nodeCount;

    // per triangle in leaf order, a corner and the two edges out of it
    private readonly float3[] _corner;
    private readonly float3[] _edge1;
    private readonly float3[] _edge2;

    public int TriangleCount { get; }

    public float3 Min { get; }

    public float3 Max { get; }

    private ParticleTriangleTree(ParticleBoundsNode[] nodes, int nodeCount, float3[] corner, float3[] edge1, float3[] edge2, float3 min, float3 max)
    {
        _nodes = nodes;
        _nodeCount = nodeCount;
        _corner = corner;
        _edge1 = edge1;
        _edge2 = edge2;
        TriangleCount = corner.Length;
        Min = min;
        Max = max;
    }

    // corners is three per triangle. triangles with no area get dropped, null if none are left
    public static ParticleTriangleTree? Build(float3[] corners, int triangleCount)
    {
        int kept = 0;
        var mins = new float3[triangleCount];
        var maxs = new float3[triangleCount];
        var keep = new int[triangleCount];
        for (int t = 0; t < triangleCount; t++)
        {
            var a = corners[t * 3];
            var b = corners[t * 3 + 1];
            var c = corners[t * 3 + 2];
            var cross = float3.Cross(b - a, c - a);
            float area = cross.x * cross.x + cross.y * cross.y + cross.z * cross.z;
            if (!(area > 0f) || !float.IsFinite(area) || !float.IsFinite(a.x + a.y + a.z + b.x + b.y + b.z + c.x + c.y + c.z))
                continue;
            mins[kept] = ParticleBoundsTree.Min(a, ParticleBoundsTree.Min(b, c));
            maxs[kept] = ParticleBoundsTree.Max(a, ParticleBoundsTree.Max(b, c));
            keep[kept] = t;
            kept++;
        }
        if (kept == 0)
            return null;

        var tree = new ParticleBoundsTree();
        tree.Build(mins, maxs, kept, LeafSize);

        var corner = new float3[kept];
        var edge1 = new float3[kept];
        var edge2 = new float3[kept];
        for (int slot = 0; slot < kept; slot++)
        {
            int t = keep[tree.Order[slot]];
            var a = corners[t * 3];
            corner[slot] = a;
            edge1[slot] = corners[t * 3 + 1] - a;
            edge2[slot] = corners[t * 3 + 2] - a;
        }
        var nodes = new ParticleBoundsNode[tree.NodeCount];
        Array.Copy(tree.Nodes, nodes, tree.NodeCount);
        return new ParticleTriangleTree(nodes, tree.NodeCount, corner, edge1, edge2, nodes[0].Min, nodes[0].Max);
    }

    // origin and direction in mesh space, direction any length, t along it. normal unnormalised and facing the ray
    public bool Raycast(in float3 origin, in float3 direction, float maxT, out float t, out float3 normal)
    {
        t = maxT;
        normal = float3.Up;
        var nodes = _nodes;
        var inverse = ParticleBoundsTree.Inverse(direction);
        float rootT = ParticleBoundsTree.Enter(origin, inverse, nodes[0].Min, nodes[0].Max, maxT);
        if (rootT < 0f)
            return false;

        Span<int> stack = stackalloc int[128];
        Span<float> near = stackalloc float[128];
        stack[0] = 0;
        near[0] = rootT;
        int top = 1;
        int hit = -1;
        float best = maxT;
        var corner = _corner;
        var edge1 = _edge1;
        var edge2 = _edge2;

        while (top > 0)
        {
            top--;
            if (near[top] > best)
                continue;
            ref var node = ref nodes[stack[top]];
            if (node.Count > 0)
            {
                int end = node.Index + node.Count;
                for (int i = node.Index; i < end; i++)
                {
                    var e1 = edge1[i];
                    var e2 = edge2[i];
                    var p = float3.Cross(direction, e2);
                    float det = e1.x * p.x + e1.y * p.y + e1.z * p.z;
                    if (det == 0f)
                        continue;
                    float inv = 1f / det;
                    var s = origin - corner[i];
                    float u = (s.x * p.x + s.y * p.y + s.z * p.z) * inv;
                    if (u < -EdgeSlack || u > 1f + EdgeSlack)
                        continue;
                    var q = float3.Cross(s, e1);
                    float v = (direction.x * q.x + direction.y * q.y + direction.z * q.z) * inv;
                    if (v < -EdgeSlack || u + v > 1f + EdgeSlack)
                        continue;
                    float at = (e2.x * q.x + e2.y * q.y + e2.z * q.z) * inv;
                    if (at < 0f || at > best)
                        continue;
                    best = at;
                    hit = i;
                }
                continue;
            }

            int left = stack[top] + 1;
            int right = node.Index;
            float tl = ParticleBoundsTree.Enter(origin, inverse, nodes[left].Min, nodes[left].Max, best);
            float tr = ParticleBoundsTree.Enter(origin, inverse, nodes[right].Min, nodes[right].Max, best);
            if (tl >= 0f && tr >= 0f)
            {
                if (top + 2 > stack.Length)
                    continue;
                bool leftFirst = tl <= tr;
                stack[top] = leftFirst ? right : left;
                near[top] = leftFirst ? tr : tl;
                top++;
                stack[top] = leftFirst ? left : right;
                near[top] = leftFirst ? tl : tr;
                top++;
            }
            else if (tl >= 0f || tr >= 0f)
            {
                if (top + 1 > stack.Length)
                    continue;
                stack[top] = tl >= 0f ? left : right;
                near[top] = tl >= 0f ? tl : tr;
                top++;
            }
        }

        if (hit < 0)
            return false;
        t = best;
        var n = float3.Cross(edge1[hit], edge2[hit]);
        if (n.x * direction.x + n.y * direction.y + n.z * direction.z > 0f)
            n = -n;
        normal = n;
        return true;
    }
}
