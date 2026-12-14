// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Lumora.Core.Components.Meshes;
using Lumora.Core.Math;
using Lumora.Core.Phos;
using Lumora.Script;

namespace Lumora.Core.Components.Utility;

// wake on source, mesh or activation changes instead of polling unchanged bounds each frame - xlinka
[ComponentCategory("Utility/Transforms")]
[DefaultUpdateOrder(100)]
public class BoundsDriver : Component
{
    public readonly SyncRef<Component> Source;

    public readonly FieldDrive<float3> Size;

    public readonly FieldDrive<float3> Center;

    // added after Scale
    [Quantity(typeof(DistanceKind))]
    public readonly Sync<float3> Padding;

    public readonly Sync<float3> Scale;

    private Component? _watched;
    private ProceduralMesh? _watchedMesh;
    private Slot? _watchedSlot;
    private object? _stampMesh;
    private int _stampClears = -1;
    private int _stampVertices = -1;
    private bool _dirty = true;
    // the wake came from a watched thing, not a field of this one
    private bool _woken;
    // reading the source can build its mesh right there, that build is the one being measured
    private bool _measuring;
    private Action<IChangeable>? _onSourceChanged;
    private Action<ProceduralMesh>? _onGeometryChanged;
    private Action<Slot>? _onActiveChanged;

    public BoundsDriver()
    {
        Source = new SyncRef<Component>(this);
        Size = new FieldDrive<float3>(this) { LocalValueOnly = true };
        Center = new FieldDrive<float3>(this) { LocalValueOnly = true };
        Padding = new Sync<float3>(this, float3.Zero);
        Scale = new Sync<float3>(this, float3.One);
    }

    public override void OnStart()
    {
        base.OnStart();
        _watchedSlot = Slot;
        if (_watchedSlot != null)
            _watchedSlot.ActiveChanged += _onActiveChanged ??= OnSlotActiveChanged;
    }

    protected override void OnSyncMemberChanged(IChangeable member)
    {
        _dirty = true;
        base.OnSyncMemberChanged(member);
    }

    public override void OnChanges()
    {
        base.OnChanges();
        // a wake from a watched thing only measures when its stamp moved or it said it changed, anything else that
        // marks this changed is a reason to measure again like it always was
        if (!_woken)
            _dirty = true;
        _woken = false;
        Refresh();
    }

    public override void OnDestroy()
    {
        Watch(null);
        WatchMesh(null);
        if (_watchedSlot != null && _onActiveChanged != null)
            _watchedSlot.ActiveChanged -= _onActiveChanged;
        _watchedSlot = null;
        base.OnDestroy();
    }

    // same gate the update had, disabled or switched off waits for the next wake with whatever it owes kept
    private void Refresh()
    {
        if (!ShouldRunUpdate)
            return;
        if (!Size.IsLinkValid && !Center.IsLinkValid)
            return;

        var source = Source.Target;
        if (!ReferenceEquals(source, _watched))
            Watch(source);
        WatchMesh(MeshOf(source));

        _measuring = true;
        try
        {
            if (!Stamp(source) && !_dirty)
                return;
            _dirty = false;

            if (source != null && !source.IsDestroyed && Measure(source, out var bounds))
            {
                Size.SetValue(Finite(bounds.Size * Scale.Value + Padding.Value));
                Center.SetValue(Finite(bounds.Center));
            }
            else
            {
                Size.SetValue(Finite(Padding.Value));
                Center.SetValue(float3.Zero);
            }
        }
        finally
        {
            _measuring = false;
        }
    }

    private void Wake()
    {
        if (_measuring || IsDestroyed)
            return;
        if (!IsChangeDirty)
            _woken = true;
        MarkChangeDirty();
    }

    private void OnSlotActiveChanged(Slot slot)
    {
        if (slot.IsActive)
            Wake();
    }

    private static ProceduralMesh? MeshOf(Component? source) => source switch
    {
        ProceduralMesh procedural => procedural,
        MeshRenderer renderer => renderer.Mesh.Target as ProceduralMesh,
        _ => null,
    };

    private void WatchMesh(ProceduralMesh? mesh)
    {
        if (ReferenceEquals(mesh, _watchedMesh))
            return;
        if (_watchedMesh != null && _onGeometryChanged != null)
            _watchedMesh.GeometryChanged -= _onGeometryChanged;
        _watchedMesh = mesh;
        if (mesh != null)
            mesh.GeometryChanged += _onGeometryChanged ??= OnGeometryChanged;
    }

    private void OnGeometryChanged(ProceduralMesh mesh) => Wake();

    // true when the watched geometry changed since the last measure
    private bool Stamp(Component? source)
    {
        object? mesh = null;
        int clears = 0;
        int vertices = 0;
        switch (source)
        {
            case ProceduralMesh procedural when procedural.PhosMesh is { } phos:
                mesh = phos;
                clears = phos.ClearCount;
                vertices = phos.VertexCount;
                break;
            case MeshRenderer renderer:
                mesh = renderer.Mesh.Target switch
                {
                    ProceduralMesh procedural => procedural.PhosMesh,
                    Lumora.Core.Assets.MeshProvider provider => provider.Asset,
                    _ => null,
                };
                if (mesh is PhosMesh rendered)
                {
                    clears = rendered.ClearCount;
                    vertices = rendered.VertexCount;
                }
                break;
            case SkinnedMeshRenderer skinned:
                mesh = skinned.MeshAsset.Asset;
                break;
        }

        if (ReferenceEquals(mesh, _stampMesh) && clears == _stampClears && vertices == _stampVertices)
            return false;
        _stampMesh = mesh;
        _stampClears = clears;
        _stampVertices = vertices;
        return true;
    }

    private bool Measure(Component source, out BoundingBox bounds)
    {
        BoundingBox local;
        bool found = source switch
        {
            ProceduralMesh procedural => Valid(local = procedural.GetBoundingBox()),
            Collider collider => Valid(local = collider.GetLocalBounds()),
            _ => SlotBoundsHelper.TryGetRendererLocalBounds(source, out local),
        };
        bounds = local;
        if (!found)
            return false;

        var from = source.Slot;
        if (from == null || ReferenceEquals(from, Slot))
            return true;

        bounds = BoundingBox.Empty;
        for (int i = 0; i < 8; i++)
        {
            var corner = new float3(
                (i & 1) == 0 ? local.Min.x : local.Max.x,
                (i & 2) == 0 ? local.Min.y : local.Max.y,
                (i & 4) == 0 ? local.Min.z : local.Max.z);
            bounds.Encapsulate(Slot.GlobalPointToLocal(from.LocalPointToGlobal(corner)));
        }
        return true;
    }

    private void Watch(Component? source)
    {
        _onSourceChanged ??= OnSourceChanged;
        if (_watched != null)
            _watched.Changed -= _onSourceChanged;
        _watched = source;
        if (_watched != null)
            _watched.Changed += _onSourceChanged;
        _dirty = true;
    }

    private void OnSourceChanged(IChangeable changed)
    {
        if (_measuring)
            return;
        _dirty = true;
        Wake();
    }

    private static bool Valid(in BoundingBox box)
        => box.Min.x <= box.Max.x && box.Min.y <= box.Max.y && box.Min.z <= box.Max.z;

    private static float3 Finite(in float3 value) => new(
        float.IsFinite(value.x) ? value.x : 0f,
        float.IsFinite(value.y) ? value.y : 0f,
        float.IsFinite(value.z) ? value.z : 0f);
}
