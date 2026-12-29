// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Lumora.Core.Assets;
using Lumora.Core.Components.Meshes;
using Lumora.Core.Math;
using Lumora.Core.Phos;

namespace Lumora.Core.Components.Interaction;

// the outside of an item near a hand, in world metres as it stands right now. what is drawn counts first since that is
// what the fingers have to look right against, colliders where nothing is drawn near -xlinka
internal sealed class GripSurface
{
    private enum Kind { Box, Sphere, Capsule, Cylinder }

    private readonly struct Solid
    {
        public readonly Kind Kind;
        public readonly float3 Centre;
        public readonly floatQ Turn;
        // box half size, else x radius and y half height
        public readonly float3 Size;

        public Solid(Kind kind, float3 centre, floatQ turn, float3 size)
        {
            Kind = kind;
            Centre = centre;
            Turn = turn.Inverse;
            Size = size;
        }

        public float Distance(float3 point)
        {
            var at = Turn * (point - Centre);
            switch (Kind)
            {
                case Kind.Sphere:
                    return at.Length - Size.x;
                case Kind.Capsule:
                    {
                        float half = MathF.Max(Size.y - Size.x, 0f);
                        at.y -= System.Math.Clamp(at.y, -half, half);
                        return at.Length - Size.x;
                    }
                case Kind.Cylinder:
                    return Outside(MathF.Sqrt(at.x * at.x + at.z * at.z) - Size.x, MathF.Abs(at.y) - Size.y, float.MinValue);
                default:
                    return Outside(MathF.Abs(at.x) - Size.x, MathF.Abs(at.y) - Size.y, MathF.Abs(at.z) - Size.z);
            }
        }

        private static float Outside(float x, float y, float z)
        {
            float ox = MathF.Max(x, 0f), oy = MathF.Max(y, 0f), oz = MathF.Max(z, 0f);
            return MathF.Sqrt(ox * ox + oy * oy + oz * oz) + MathF.Min(MathF.Max(x, MathF.Max(y, z)), 0f);
        }
    }

    private readonly List<Solid> _solids = new();
    private readonly List<(float3 A, float3 B, float3 C)> _triangles = new();

    public bool Empty => _solids.Count == 0 && _triangles.Count == 0;
    public int Triangles => _triangles.Count;
    public int Solids => _solids.Count;

    public static GripSurface Near(Slot item, float3 centre, float radius)
    {
        var surface = new GripSurface();
        foreach (var slot in Parts(item))
        {
            foreach (var component in slot.Components)
            {
                if (!component.Enabled.Value || component.IsDestroyed)
                    continue;
                if (component is SkinnedMeshRenderer skinned)
                    surface.Take(skinned.MeshAsset.Asset?.MeshData, slot, centre, radius);
                else if (component is MeshRenderer renderer)
                    surface.Take(ConvexHullPointSource.GetMesh(renderer.Mesh.Target as Component), slot, centre, radius);
            }
        }
        if (!surface.Empty)
            return surface;
        foreach (var slot in Parts(item))
        {
            foreach (var component in slot.Components)
            {
                if (component is Collider { IsDestroyed: false } collider && collider.Enabled.Value)
                    surface.Take(collider, centre, radius);
            }
        }
        return surface;
    }

    // active slots of the item itself, skips hands and editor handles parented to it
    private static IEnumerable<Slot> Parts(Slot item)
    {
        if (!item.ActiveSelf.Value || item.IsDestroyed || OwnParts.IsBody(item))
            yield break;
        yield return item;
        foreach (var child in item.Children)
        {
            if (child.IsLocalElement)
                continue;
            foreach (var part in Parts(child))
                yield return part;
        }
    }


    private void Take(Collider collider, float3 centre, float radius)
    {
        var slot = collider.Slot;
        var scale = slot.GlobalScale;
        scale = new float3(MathF.Abs(scale.x), MathF.Abs(scale.y), MathF.Abs(scale.z));
        float round = MathF.Max(scale.x, scale.z);
        var at = slot.LocalPointToGlobal(collider.Offset.Value);
        var turn = slot.GlobalRotation;
        switch (collider)
        {
            case BoxCollider box:
                _solids.Add(new Solid(Kind.Box, at, turn, box.Size.Value * 0.5f * scale));
                break;
            case SphereCollider sphere:
                _solids.Add(new Solid(Kind.Sphere, at, turn, new float3(sphere.Radius.Value * MathF.Max(round, scale.y), 0f, 0f)));
                break;
            case CapsuleCollider capsule:
                _solids.Add(new Solid(Kind.Capsule, at, turn, new float3(capsule.Radius.Value * round, capsule.Height.Value * 0.5f * scale.y, 0f)));
                break;
            case CylinderCollider cylinder:
                _solids.Add(new Solid(Kind.Cylinder, at, turn, new float3(cylinder.Radius.Value * round, cylinder.Height.Value * 0.5f * scale.y, 0f)));
                break;
            case ConeCollider cone:
                {
                    float half = cone.Height.Value * 0.5f;
                    var tip = slot.LocalPointToGlobal(cone.Offset.Value + new float3(0f, half, 0f));
                    var foot = slot.LocalPointToGlobal(cone.Offset.Value - new float3(0f, half, 0f));
                    const int sides = 24;
                    for (int i = 0; i < sides; i++)
                    {
                        var a = Rim(i);
                        var b = Rim(i + 1);
                        Take(tip, a, b, centre, radius);
                        Take(foot, b, a, centre, radius);
                    }

                    float3 Rim(int i)
                    {
                        float angle = i * 2f * MathF.PI / sides;
                        return slot.LocalPointToGlobal(cone.Offset.Value
                            + new float3(MathF.Cos(angle) * cone.Radius.Value, -half, MathF.Sin(angle) * cone.Radius.Value));
                    }
                    break;
                }
            case TriangleCollider triangle:
                Take(slot.LocalPointToGlobal(triangle.A.Value), slot.LocalPointToGlobal(triangle.B.Value), slot.LocalPointToGlobal(triangle.C.Value), centre, radius);
                break;
            case MeshCollider mesh:
                Take(ConvexHullPointSource.GetMesh(mesh.Mesh.Target), slot, centre, radius);
                break;
            case ConvexHullCollider hull:
                {
                    var points = new List<float3>();
                    var faces = new List<int>();
                    ConvexHullSolver.Solve(hull.GetHullPoints(), 0f, points, faces);
                    var offset = hull.Offset.Value;
                    for (int i = 0; i + 2 < faces.Count; i += 3)
                        Take(slot.LocalPointToGlobal(points[faces[i]] + offset), slot.LocalPointToGlobal(points[faces[i + 1]] + offset),
                            slot.LocalPointToGlobal(points[faces[i + 2]] + offset), centre, radius);
                    break;
                }
        }
    }

    private void Take(PhosMesh? mesh, Slot slot, float3 centre, float radius)
    {
        if (mesh == null)
            return;
        var positions = mesh.RawPositions;
        int vertices = System.Math.Min(mesh.VertexCount, positions.Length);
        // points well past the hand are dropped in the meshs own space, a big one has a million of them
        var local = slot.GlobalPointToLocal(centre);
        var scale = slot.GlobalScale;
        float least = MathF.Min(MathF.Abs(scale.x), MathF.Min(MathF.Abs(scale.y), MathF.Abs(scale.z)));
        if (least < 1e-6f)
            return;
        float reach = radius / least;
        var transform = slot.GlobalTransform;
        foreach (var submesh in mesh.Submeshes)
        {
            if (submesh is not PhosTriangleSubmesh triangles)
                continue;
            for (int i = 0; i < triangles.Count; i++)
            {
                triangles.GetIndicesUnsafe(i, out int a, out int b, out int c);
                if ((uint)a >= (uint)vertices || (uint)b >= (uint)vertices || (uint)c >= (uint)vertices)
                    continue;
                if (Apart(positions[a], positions[b], positions[c], local, reach))
                    continue;
                Take(transform.MultiplyPoint(positions[a]), transform.MultiplyPoint(positions[b]), transform.MultiplyPoint(positions[c]), centre, radius);
            }
        }
    }

    private static bool Apart(in float3 a, in float3 b, in float3 c, in float3 centre, float reach)
        => MathF.Min(a.x, MathF.Min(b.x, c.x)) > centre.x + reach || MathF.Max(a.x, MathF.Max(b.x, c.x)) < centre.x - reach
            || MathF.Min(a.y, MathF.Min(b.y, c.y)) > centre.y + reach || MathF.Max(a.y, MathF.Max(b.y, c.y)) < centre.y - reach
            || MathF.Min(a.z, MathF.Min(b.z, c.z)) > centre.z + reach || MathF.Max(a.z, MathF.Max(b.z, c.z)) < centre.z - reach;

    private void Take(float3 a, float3 b, float3 c, float3 centre, float radius)
    {
        if ((Nearest(centre, a, b, c) - centre).LengthSquared <= radius * radius)
            _triangles.Add((a, b, c));
    }

    // distance from the segment to the surface, negative inside a collider. drawn meshes have no inside
    public float Distance(float3 from, float3 to)
    {
        const int steps = 6;
        float least = float.MaxValue;
        for (int i = 0; i <= steps; i++)
        {
            var point = from + (to - from) * (i / (float)steps);
            for (int s = 0; s < _solids.Count; s++)
                least = MathF.Min(least, _solids[s].Distance(point));
            float nearest = float.MaxValue;
            for (int t = 0; t < _triangles.Count; t++)
            {
                var (a, b, c) = _triangles[t];
                nearest = MathF.Min(nearest, (Nearest(point, a, b, c) - point).LengthSquared);
            }
            if (nearest < float.MaxValue)
                least = MathF.Min(least, MathF.Sqrt(nearest));
        }
        return least;
    }

    private static float3 Nearest(float3 p, float3 a, float3 b, float3 c)
    {
        var ab = b - a;
        var ac = c - a;
        var ap = p - a;
        float d1 = float3.Dot(ab, ap), d2 = float3.Dot(ac, ap);
        if (d1 <= 0f && d2 <= 0f)
            return a;
        var bp = p - b;
        float d3 = float3.Dot(ab, bp), d4 = float3.Dot(ac, bp);
        if (d3 >= 0f && d4 <= d3)
            return b;
        float vc = d1 * d4 - d3 * d2;
        if (vc <= 0f && d1 >= 0f && d3 <= 0f)
            return a + ab * (d1 / (d1 - d3));
        var cp = p - c;
        float d5 = float3.Dot(ab, cp), d6 = float3.Dot(ac, cp);
        if (d6 >= 0f && d5 <= d6)
            return c;
        float vb = d5 * d2 - d1 * d6;
        if (vb <= 0f && d2 >= 0f && d6 <= 0f)
            return a + ac * (d2 / (d2 - d6));
        float va = d3 * d6 - d5 * d4;
        if (va <= 0f && d4 - d3 >= 0f && d5 - d6 >= 0f)
            return b + (c - b) * ((d4 - d3) / (d4 - d3 + (d5 - d6)));
        float sum = va + vb + vc;
        return MathF.Abs(sum) < 1e-20f ? a : a + ab * (vb / sum) + ac * (vc / sum);
    }
}
