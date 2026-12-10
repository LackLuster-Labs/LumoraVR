// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Lumora.Core;
using Lumora.Core.Assets;
using Lumora.Core.Components.Meshes;
using Lumora.Core.Math;
using Lumora.Core.Phos;
using Lumora.Script;

namespace Lumora.Core.Components;

// particles kept out of the convex hull of a mesh or of listed points, or kept in it with Inside. for the shapes a
// sphere, capsule or box sits badly on, a skull, a jaw, a tapered tail. the mesh is read in this slots own space so
// it goes on the slot whose renderer draws it - xlinka
[ComponentCategory("Physics/Spring Chains")]
public class SpringHullCollider : Component, ISpringCollider
{
    // a mesh or a renderer whose mesh is taken, optional when Points is filled
    public readonly SyncRef<Component> Mesh;

    // local space, used alone or on top of Mesh
    public readonly SyncFieldList<float3> Points;

    [Quantity(typeof(DistanceKind))]
    public readonly Sync<float3> Offset;

    // keeps particles inside, for hair or fluff that must stay within the shape
    public readonly Sync<bool> Inside;

    private readonly MeshSourceWatch _watch;
    private readonly Action<float3> _pointChanged;
    private readonly List<float3> _gathered = new();
    private readonly List<float3> _hull = new();
    private readonly List<int> _triangles = new();
    private float4[] _planes = Array.Empty<float4>();
    private float3 _centre, _half;
    private int _version;
    private int _built = -1;
    private int _retries;
    private ProceduralMesh? _procedural;

    public SpringHullCollider()
    {
        Mesh = new SyncRef<Component>(this);
        Points = new SyncFieldList<float3>(this);
        Offset = new Sync<float3>(this, float3.Zero);
        Inside = new Sync<bool>(this, false);
        _watch = new MeshSourceWatch(() => _version++);
        _pointChanged = _ => _version++;
    }

    // faces the shape has now, 0 while the mesh is still loading
    public int FaceCount
    {
        get
        {
            if (_built != _version)
                Build();
            return _planes.Length;
        }
    }

    public override void OnAwake()
    {
        base.OnAwake();
        Mesh.OnChanged += _ =>
        {
            _retries = 0;
            Follow();
        };
        Points.ElementsAdded += (_, index, count) => FollowPoints(index, count, true);
        Points.ElementsRemoving += (_, index, count) => FollowPoints(index, count, false);
        Points.OnChanged += _ => _version++;
        FollowPoints(0, Points.Count, true);
    }

    public override void OnStart()
    {
        base.OnStart();
        Follow();
    }

    public override void OnDestroy()
    {
        _watch.Watch(null);
        FollowRebuilds(null);
        base.OnDestroy();
    }

    // geometry edited behind the Mesh ref raises nothing on this side, this takes it again
    [SyncMethod]
    public void RebuildHull() => _version++;

    // the list only reports adds and removes, a point written in place needs its own listener
    private void FollowPoints(int index, int count, bool follow)
    {
        for (int i = index; i < index + count && i < Points.Count; i++)
        {
            var point = Points.GetElement(i);
            if (point == null)
                continue;
            point.OnChanged -= _pointChanged;
            if (follow)
                point.OnChanged += _pointChanged;
        }
    }

    // a loaded mesh arrives through the watch, a procedural one builds within a few frames
    private void Follow()
    {
        _version++;
        if (IsDestroyed || World == null)
            return;
        var source = ConvexHullPointSource.Resolve(Mesh.Target);
        _watch.Watch(source as IAssetProvider);
        FollowRebuilds(source as ProceduralMesh);
        if (source is not ProceduralMesh || ConvexHullPointSource.IsReady(source) || _retries++ > 600)
            return;
        World.RunInUpdates(10, Follow);
    }

    private void FollowRebuilds(ProceduralMesh? procedural)
    {
        if (ReferenceEquals(procedural, _procedural))
            return;
        if (_procedural != null)
            _procedural.Regenerated -= Rebuilt;
        _procedural = procedural;
        if (procedural != null)
            procedural.Regenerated += Rebuilt;
    }

    private void Rebuilt(ProceduralMesh mesh) => _version++;

    // faces of the hull in local space, solved again only after a change. near copies of a face are left out
    private void Build()
    {
        _built = _version;
        _planes = Array.Empty<float4>();
        ConvexHullPointSource.Gather(ConvexHullPointSource.Resolve(Mesh.Target), Points, _gathered);
        if (ConvexHullSolver.Solve(_gathered, 0f, _hull, _triangles) != ConvexHullSolver.Result.Volume)
            return;

        float3 min = _hull[0], max = _hull[0];
        foreach (var p in _hull)
        {
            min = new float3(MathF.Min(min.x, p.x), MathF.Min(min.y, p.y), MathF.Min(min.z, p.z));
            max = new float3(MathF.Max(max.x, p.x), MathF.Max(max.y, p.y), MathF.Max(max.z, p.z));
        }
        _centre = (min + max) * 0.5f;
        _half = (max - min) * 0.5f;
        float extent = MathF.Max(_half.x, MathF.Max(_half.y, _half.z)) * 2f;

        var planes = new List<float4>();
        for (int t = 0; t + 2 < _triangles.Count; t += 3)
        {
            float3 a = _hull[_triangles[t]], b = _hull[_triangles[t + 1]], c = _hull[_triangles[t + 2]];
            double ux = (double)b.x - a.x, uy = (double)b.y - a.y, uz = (double)b.z - a.z;
            double vx = (double)c.x - a.x, vy = (double)c.y - a.y, vz = (double)c.z - a.z;
            double nx = uy * vz - uz * vy, ny = uz * vx - ux * vz, nz = ux * vy - uy * vx;
            double length = System.Math.Sqrt(nx * nx + ny * ny + nz * nz);
            if (length <= 0)
                continue;
            var plane = new float4((float)(nx / length), (float)(ny / length), (float)(nz / length),
                (float)((nx * a.x + ny * a.y + nz * a.z) / length));
            bool copy = false;
            foreach (var other in planes)
            {
                if (plane.x * other.x + plane.y * other.y + plane.z * other.z > 0.99999f && MathF.Abs(plane.w - other.w) <= extent * 1e-5f)
                {
                    copy = true;
                    break;
                }
            }
            if (!copy)
                planes.Add(plane);
        }
        _planes = planes.ToArray();
    }

    public bool TryGetShape(out SpringColliderShape shape)
    {
        if (!Enabled || Slot == null || Slot.IsDestroyed)
        {
            shape = default;
            return false;
        }
        if (_built != _version)
            Build();
        if (_planes.Length == 0)
        {
            shape = default;
            return false;
        }

        var gs = Slot.GlobalScale;
        var invScale = new float3(
            1f / MathF.Max(MathF.Abs(gs.x), 1e-4f),
            1f / MathF.Max(MathF.Abs(gs.y), 1e-4f),
            1f / MathF.Max(MathF.Abs(gs.z), 1e-4f));
        shape = SpringColliderShape.FromHull(Slot.LocalToWorld, Slot.WorldToLocal, Offset.Value, _planes, in _centre, in _half, in invScale);
        shape.Inside = Inside.Value;
        return true;
    }
}
