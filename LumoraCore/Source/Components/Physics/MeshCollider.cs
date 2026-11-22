// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core;
using Lumora.Core.Assets;
using Lumora.Core.Components.Meshes;
using Lumora.Core.Math;
using Lumora.Core.Physics;
using LumoraLogger = Lumora.Core.Logging.Logger;

namespace Lumora.Core.Components;

[ComponentCategory("Physics/Colliders")]
public class MeshCollider : Collider
{
    public readonly SyncRef<Component> Mesh;

    // convex hull, better performance but less accurate
    public readonly Sync<bool> Convex;

    public MeshCollider()
    {
        Mesh = new SyncRef<Component>(this);
        Convex = new Sync<bool>(this, false);
        _watch = new MeshSourceWatch(() =>
        {
            if (!IsDestroyed)
                RunApplyChanges();
        });
        _meshRebuilt = OnMeshRebuilt;
    }

    private int _meshReadyRetries;

    // registered as a mesh reference not polled, a mesh only a collider uses would never bloody load otherwise -xlinka
    private readonly MeshSourceWatch _watch;

    public override void OnDestroy()
    {
        _watch.Watch(null);
        FollowRebuilds(null);
        base.OnDestroy();
    }

    // a procedural mesh rebuilds from its own fields and the reference never changes, without this the shape stays
    // whatever it was cooked from first
    private readonly System.Action<ProceduralMesh> _meshRebuilt;
    private ProceduralMesh? _rebuildSource;

    private void FollowRebuilds(Component? source)
    {
        var procedural = source as ProceduralMesh;
        if (ReferenceEquals(procedural, _rebuildSource))
            return;
        if (_rebuildSource != null)
            _rebuildSource.Regenerated -= _meshRebuilt;
        _rebuildSource = procedural;
        if (procedural != null)
            procedural.Regenerated += _meshRebuilt;
    }

    private void OnMeshRebuilt(ProceduralMesh mesh)
    {
        if (!IsDestroyed && ReferenceEquals(mesh, Mesh.Target))
            RunApplyChanges();
    }

    public override void OnAwake()
    {
        base.OnAwake();
        Mesh.OnChanged += _ =>
        {
            _meshReadyRetries = 0;
            RunApplyChanges();
            ArmMeshReadyRetry();
        };
        Convex.OnChanged += _ => RunApplyChanges();
    }

    public override void OnStart()
    {
        base.OnStart();
        ArmMeshReadyRetry();
    }

    // provider meshes decode async and arrive through the watch. a procedural mesh builds within a frame or two,
    // recheck a few frames apart until it has -xlinka
    private void ArmMeshReadyRetry()
    {
        if (IsDestroyed || World == null)
            return;

        _watch.Watch(Mesh.Target as IAssetProvider);
        FollowRebuilds(Mesh.Target);

        bool ready = Mesh.Target switch
        {
            ProceduralMesh procedural => procedural.PhosMesh != null,
            MeshProvider provider => provider.Asset?.MeshData != null,
            _ => false
        };

        if (ready)
        {
            RunApplyChanges();
            return;
        }

        if (Mesh.Target is not ProceduralMesh || _meshReadyRetries++ > 600)
            return;

        World.RunInUpdates(10, ArmMeshReadyRetry);
    }

    public override BoundingBox GetLocalBounds()
    {
        // mesh bounds plus Offset. until the mesh resolves on a joiner or async decode report a zero-size box at
        // Offset, dont make up a size
        if (TryGetMeshBounds(out BoundingBox local))
        {
            return new BoundingBox(local.Min + Offset.Value, local.Max + Offset.Value);
        }

        return new BoundingBox(Offset.Value, Offset.Value);
    }

    // swaps the trimesh for a box over the mesh bounds with the same settings, far cheaper when the shape needn't be exact
    [SyncMethod]
    public void ReplaceWithBox()
    {
        if (!TryGetMeshBounds(out var bounds))
            return;
        var box = Slot.AttachComponent<BoxCollider>();
        box.Offset.Value = bounds.Center + Offset.Value;
        box.Size.Value = bounds.Size;
        box.Type.Value = Type.Value;
        box.Mass.Value = Mass.Value;
        box.CharacterCollider.Value = CharacterCollider.Value;
        box.IgnoreRaycasts.Value = IgnoreRaycasts.Value;
        box.Friction.Value = Friction.Value;
        box.Bounce.Value = Bounce.Value;
        box.Enabled.Value = Enabled.Value;
        Destroy();
    }

    // swaps the trimesh for the mesh's convex hull with the same settings
    // a moving body can carry it, and it's far cheaper than every triangle when hollows don't matter
    [SyncMethod]
    public void ReplaceWithConvexHull()
    {
        if (Mesh.Target is not (ProceduralMesh or MeshProvider))
            return;
        var hull = ConvexHullCollider.Ensure(Slot, Mesh.Target);
        hull.Offset.Value = Offset.Value;
        hull.Type.Value = Type.Value;
        hull.Mass.Value = Mass.Value;
        hull.CharacterCollider.Value = CharacterCollider.Value;
        hull.IgnoreRaycasts.Value = IgnoreRaycasts.Value;
        hull.Friction.Value = Friction.Value;
        hull.Bounce.Value = Bounce.Value;
        hull.Enabled.Value = Enabled.Value;
        Destroy();
    }

    // swaps the trimesh for several hulls via a dialog. a chair keeps the gap under its seat and every part can still
    // go on a moving body
    [SyncMethod]
    [InspectorOnly]
    public void SplitIntoConvexHulls()
    {
        if (Mesh.Target is ProceduralMesh or MeshProvider)
            ConvexSplitDialog.Open(this);
    }

    private bool TryGetMeshBounds(out BoundingBox bounds)
    {
        switch (Mesh.Target)
        {
            case ProceduralMesh procedural:
                bounds = procedural.GetBoundingBox();
                return true;
            case MeshProvider provider when provider.Asset != null:
                bounds = provider.Asset.Bounds;
                return true;
        }

        bounds = default;
        return false;
    }
}

