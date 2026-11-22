// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Collections.Generic;
using System.Runtime.CompilerServices;
using Lumora.Core.Components.Interaction;
using Lumora.Core.Math;
using Lumora.Core.Phos;

namespace Lumora.Core.Components.Meshes;

// append only, the array sends new points and the mesh redoes its tail. unsent points are a local tail on the drawing
// machine -xlinka
[ComponentCategory("Assets/Procedural Meshes")]
public class StrokeMesh : ProceduralMesh
{
    public readonly Sync<BrushTip> Tip;

    // local space, w is the width at that point
    public readonly SyncArray<float4> Points;

    // face direction per point for the ribbon, empty for other tips
    public readonly SyncArray<float3> Facing;

    // base colour the confetti chips scatter around
    public readonly Sync<colorHDR> Tint;

    public readonly Sync<int> Seed;

    // set on brush release, nothing is added after
    public readonly Sync<bool> Finished;

    private readonly StrokeGeometry _geometry = new();
    private readonly List<float4> _points = new();
    private readonly List<float3> _facing = new();
    private readonly List<float4> _tailPoints = new();
    private readonly List<float3> _tailFacing = new();
    private int _firstChanged;
    private bool _queued;
    private BrushTip _tip;
    private colorHDR _tint;
    private int _seed;

    private static readonly ConditionalWeakTable<World, List<StrokeMesh>> Registry = new();

    public StrokeMesh()
    {
        Tip = new Sync<BrushTip>(this, BrushTip.Tube);
        Points = new SyncArray<float4>();
        Facing = new SyncArray<float3>();
        Tint = new Sync<colorHDR>(this, new colorHDR(1f, 1f, 1f, 1f));
        Seed = new Sync<int>(this, 0);
        Finished = new Sync<bool>(this, false);
    }

    public int PointCount => Points.Count;

    public int TriangleCount => _geometry.TriangleCount;

    public bool HasLiveTail => _tailPoints.Count > 0;

    public static IReadOnlyList<StrokeMesh> In(World? world)
    {
        if (world != null && Registry.TryGetValue(world, out var list))
            return list;
        return System.Array.Empty<StrokeMesh>();
    }

    public override void OnAwake()
    {
        base.OnAwake();
        Points.ElementsAdded += (_, start, _) => Changed(start);
        Points.ElementsRemoved += (_, _, _) => Changed(0);
        Points.DataWritten += (_, start, _) => Changed(start);
        Facing.ElementsAdded += (_, start, _) => Changed(start);
        Facing.ElementsRemoved += (_, _, _) => Changed(0);
        Facing.DataWritten += (_, start, _) => Changed(start);
        Tip.OnChanged += _ => Changed(0);
        Tint.OnChanged += _ => Changed(0);
        Seed.OnChanged += _ => Changed(0);
        Finished.OnChanged += _ => Changed(int.MaxValue - 1);
    }

    public override void OnStart()
    {
        _firstChanged = 0;
        base.OnStart();
        if (World != null)
        {
            var list = Registry.GetOrCreateValue(World);
            if (!list.Contains(this))
                list.Add(this);
        }
    }

    public override void OnDestroy()
    {
        if (World != null && Registry.TryGetValue(World, out var list))
            list.Remove(this);
        base.OnDestroy();
    }

    // drawing user's unsent points past the shared ones, this machine only. empty lists clear it
    public void SetLiveTail(List<float4> points, List<float3> facing)
    {
        int synced = Points.Count;
        _tailPoints.Clear();
        _tailPoints.AddRange(points);
        _tailFacing.Clear();
        _tailFacing.AddRange(facing);
        _firstChanged = System.Math.Min(_firstChanged, synced);
    }

    public void RefreshNow()
    {
        if (PhosMesh == null || IsDestroyed || _firstChanged == int.MaxValue)
            return;
        RegenerateMesh();
    }

    private void Changed(int index)
    {
        if (index < _firstChanged)
            _firstChanged = index;
        Queue();
    }

    // points land one array at a time and both arrays usually change together, so rebuild once at the next sync point
    private void Queue()
    {
        if (PhosMesh == null || _queued || World == null || IsDestroyed)
            return;
        _queued = true;
        World.RunSynchronously(() =>
        {
            _queued = false;
            if (!IsDestroyed && _firstChanged != int.MaxValue)
                RegenerateMesh();
        });
    }

    protected override void PrepareAssetUpdateData()
    {
        _tip = Tip.Value;
        _tint = Tint.Value;
        _seed = Seed.Value;
        _points.Clear();
        _facing.Clear();
        foreach (var p in Points)
            _points.Add(p);
        bool facing = Facing.Count > 0;
        if (facing)
        {
            foreach (var f in Facing)
                _facing.Add(f);
        }
        if (!Finished.Value && _tailPoints.Count > 0)
        {
            _points.AddRange(_tailPoints);
            if (facing || _points.Count == _tailPoints.Count)
                _facing.AddRange(_tailFacing);
        }
    }

    protected override void UpdateMeshData(PhosMesh mesh)
    {
        int first = _firstChanged;
        _firstChanged = int.MaxValue;
        _geometry.Build(mesh, _tip, _tint, _seed, _points, _facing, first == int.MaxValue - 1 ? _points.Count : first);
        // a stroke being drawn changes every frame, hashing it for a shared copy is wasted
        uploadHint[MeshUploadHint.Flag.Deforming] = !Finished.Value;
    }

    protected override void ClearMeshData()
    {
        _geometry.Reset();
        _firstChanged = 0;
    }

    // local-space point bounds incl widths, false for an empty stroke
    public bool TryGetPointBounds(out float3 min, out float3 max)
    {
        min = max = float3.Zero;
        bool any = false;
        foreach (var p in Points)
        {
            float r = p.w * 0.5f;
            var lo = new float3(p.x - r, p.y - r, p.z - r);
            var hi = new float3(p.x + r, p.y + r, p.z + r);
            if (!any)
            {
                min = lo;
                max = hi;
                any = true;
                continue;
            }
            min = new float3(System.MathF.Min(min.x, lo.x), System.MathF.Min(min.y, lo.y), System.MathF.Min(min.z, lo.z));
            max = new float3(System.MathF.Max(max.x, hi.x), System.MathF.Max(max.y, hi.y), System.MathF.Max(max.z, hi.z));
        }
        return any;
    }

    // approx distance from a world point to the surface, closest point minus its half width
    public float DistanceTo(float3 worldPoint)
    {
        if (Slot == null || IsDestroyed)
            return float.MaxValue;
        var local = Slot.GlobalPointToLocal(worldPoint);
        float best = float.MaxValue;
        foreach (var p in Points)
            best = System.MathF.Min(best, float3.Distance(local, p.xyz) - p.w * 0.5f);
        return best == float.MaxValue ? best : System.MathF.Max(best, 0f) * Slot.GlobalScale.x;
    }

    // world-space sphere test, measured in the stroke's local space so a grabbed and scaled stroke is tested where it's drawn
    public bool Touches(float3 worldCentre, float worldRadius)
    {
        if (Slot == null || IsDestroyed)
            return false;
        var local = Slot.GlobalPointToLocal(worldCentre);
        float scale = Slot.GlobalScale.x;
        float radius = scale > 1e-6f ? worldRadius / scale : worldRadius;
        if (!TryGetPointBounds(out var min, out var max))
            return false;
        if (local.x < min.x - radius || local.y < min.y - radius || local.z < min.z - radius
            || local.x > max.x + radius || local.y > max.y + radius || local.z > max.z + radius)
            return false;
        foreach (var p in Points)
        {
            float reach = radius + p.w * 0.5f;
            if (float3.DistanceSquared(local, p.xyz) <= reach * reach)
                return true;
        }
        return false;
    }
}
