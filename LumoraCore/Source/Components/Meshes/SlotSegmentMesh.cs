// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Lumora.Core.Math;
using Lumora.Core.Phos;
using Lumora.Script;

namespace Lumora.Core.Components.Meshes;

// rebuilt as either end or this slot moves, an unset end is this slot
[ComponentCategory("Assets/Procedural Meshes")]
public class SlotSegmentMesh : ProceduralMesh
{
    private const int Sides = 6;

    [Quantity(typeof(DistanceKind))]
    public readonly Sync<float> Radius;

    public readonly SyncRef<Slot> PointA;

    public readonly SyncRef<Slot> PointB;

    private PhosTriangleSubmesh? _submesh;
    private int _firstVertex;
    private float3 _pointA;
    private float3 _pointB;
    private float _radius;

    private Slot? _watchedA;
    private Slot? _watchedB;
    private Slot? _watchedSelf;
    private readonly Action<Slot> _moved;

    public SlotSegmentMesh()
    {
        Radius = new Sync<float>(this, 0.01f);
        PointA = new SyncRef<Slot>(this);
        PointB = new SyncRef<Slot>(this);
        _moved = _ => MeshChanged();
    }

    public Slot CurrentPointA => PointA.Target is { IsDestroyed: false } a ? a : Slot;

    public Slot CurrentPointB => PointB.Target is { IsDestroyed: false } b ? b : Slot;

    public float3 GlobalPointA
    {
        get => CurrentPointA.GlobalPosition;
        set => CurrentPointA.GlobalPosition = value;
    }

    public float3 GlobalPointB
    {
        get => CurrentPointB.GlobalPosition;
        set => CurrentPointB.GlobalPosition = value;
    }

    public float3 LocalPointA
    {
        get => Slot.GlobalPointToLocal(GlobalPointA);
        set => GlobalPointA = Slot.LocalPointToGlobal(value);
    }

    public float3 LocalPointB
    {
        get => Slot.GlobalPointToLocal(GlobalPointB);
        set => GlobalPointB = Slot.LocalPointToGlobal(value);
    }

    public override void OnAwake()
    {
        base.OnAwake();
        SubscribeToChanges(Radius);
        PointA.OnChanged += _ => Rewatch();
        PointB.OnChanged += _ => Rewatch();
    }

    public override void OnStart()
    {
        base.OnStart();
        Rewatch();
    }

    public override void OnDestroy()
    {
        Watch(ref _watchedA, null);
        Watch(ref _watchedB, null);
        Watch(ref _watchedSelf, null);
        base.OnDestroy();
    }

    private void Rewatch()
    {
        if (IsDestroyed || Slot == null)
            return;
        Watch(ref _watchedSelf, Slot);
        Watch(ref _watchedA, CurrentPointA == Slot ? null : CurrentPointA);
        Watch(ref _watchedB, CurrentPointB == Slot ? null : CurrentPointB);
        if (IsStarted)
            MeshChanged();
    }

    private void Watch(ref Slot? watched, Slot? slot)
    {
        if (ReferenceEquals(watched, slot))
            return;
        if (watched != null)
            watched.WorldTransformChanged -= _moved;
        watched = slot;
        if (slot != null)
            slot.WorldTransformChanged += _moved;
    }

    protected override void PrepareAssetUpdateData()
    {
        _pointA = Finite(LocalPointA);
        _pointB = Finite(LocalPointB);
        float radius = Radius.Value;
        _radius = float.IsFinite(radius) ? MathF.Max(0f, radius) : 0f;
    }

    private static float3 Finite(float3 v)
        => new(float.IsFinite(v.x) ? v.x : 0f, float.IsFinite(v.y) ? v.y : 0f, float.IsFinite(v.z) ? v.z : 0f);

    protected override void UpdateMeshData(PhosMesh mesh)
    {
        bool setup = _submesh == null;
        int vertices = CappedTube.VertexCount(Sides);
        if (setup)
        {
            mesh.HasNormals = true;
            mesh.HasTangents = true;
            mesh.HasUV0s = true;
            _firstVertex = mesh.VertexCount;
            mesh.IncreaseVertexCount(vertices);
            _submesh = new PhosTriangleSubmesh(mesh);
            mesh.Submeshes.Add(_submesh);
            CappedTube.Connect(_submesh, _firstVertex, Sides);
        }
        CappedTube.Write(mesh, _firstVertex, Sides, _pointA, _pointB, _radius, float2.One, float2.Zero);
        PhosNormals.Tangents(mesh, _submesh!, 0, CappedTube.TriangleCount(Sides), _firstVertex, vertices);
        uploadHint[MeshUploadHint.Flag.Geometry] = setup;
    }

    protected override void ClearMeshData()
    {
        _submesh = null;
    }
}
