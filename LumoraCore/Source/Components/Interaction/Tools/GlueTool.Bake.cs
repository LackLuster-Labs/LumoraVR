// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Collections;
using System.Collections.Generic;
using System.Threading.Tasks;
using Lumora.Core.Assets;
using Lumora.Core.Components.Meshes;
using Lumora.Core.Components.Scripting;
using Lumora.Core.Localization;
using Lumora.Core.Math;
using Lumora.Core.Security;
using Lumora.Warden;

namespace Lumora.Core.Components.Interaction;

// bakes to one mesh at unit scale with the pivot centred
// reused assets outlive the original and one undo brings it back
public sealed partial class GlueTool
{
    private const float FlashSeconds = 0.5f;
    private static readonly color BakedFlash = new(1f, 0.6f, 0.15f, 1f);

    private bool _baking;

    private sealed class Job
    {
        public Slot Root = null!;
        public Slot Parent = null!;
        public float3 Position;
        public floatQ Rotation;
        public bool AlwaysGrabbable;
        public bool ResealForOwner;
        public (string Maker, string Name)? Marked;
        public Slot? Card;
    }

    // object the piece belongs to, same resolve as any click on a piece
    private static Slot? BakeRootOf(Slot? hit)
    {
        if (hit == null || hit.IsDestroyed || ImmutableComponent.IsProtected(hit))
            return null;
        var root = hit.GetComponentInParents<ObjectRoot>()?.Slot ?? ResolveObjectRoot(hit);
        return root == null || root.IsRootSlot ? null : root;
    }

    private bool BakeUnderBeam()
    {
        var hit = DrawnUnderBeam(skinned: true);
        return hit != null && BakeRootOf(hit.Slot) is { } root && StartBake(root, alwaysGrabbable: true, card: null);
    }

    private bool StartBake(Slot root, bool alwaysGrabbable, Slot? card)
    {
        var world = World;
        var store = Engine.Current?.LocalDB;
        if (_baking || world == null || store == null || EditingBlocked || SpawnBlocked || IsOffLimits(root) || !root.MayDestroy())
            return false;
        if (root.GetComponentInChildren<UserRoot>() != null)
            return false;
        if (ItemSeals.RefusesHere(root, SealRule.SaveCopy))
            return false;
        if (PublishedWorldCopies.RefusesObject(root, world.LocalUser, out var copyRefusal))
        {
            ToolNotice.Say(world, PublishedWorldCopies.RefusedShort.Resolve(), copyRefusal ?? string.Empty);
            return false;
        }
        var parent = root.Parent ?? world.RootSlot;
        if (parent == null)
            return false;

        var center = SlotBoundsHelper.TryComputeWorldBounds(root, out var bounds) ? bounds.Center : root.GlobalPosition;
        var job = new Job
        {
            Root = root,
            Parent = parent,
            Position = parent.GlobalPointToLocal(center),
            Rotation = parent.GlobalRotationToLocal(root.GlobalRotation),
            AlwaysGrabbable = alwaysGrabbable,
            Card = card,
        };

        var covering = new List<AvatarProtection>();
        ItemSeals.Covering(root, covering);
        string? account = ItemSeals.AccountOf(world.LocalUser);
        foreach (var seal in covering)
            job.ResealForOwner |= seal.IsOwnedBy(account);
        foreach (var mark in OwnParts.Components<PackageMark>(root))
        {
            if (!string.IsNullOrEmpty(mark.Maker.Value))
                job.Marked = (mark.Maker.Value, mark.MakerName.Value ?? string.Empty);
        }

        var worldToBaked = (parent.LocalToWorld * float4x4.TRS(job.Position, job.Rotation, float3.One)).Inverse;
        var pieces = new List<MeshBake.Piece>();
        int notReady = 0;
        Gather(root, worldToBaked, pieces, ref notReady);
        if (notReady > 0)
        {
            ToolNotice.Say(world, LocaleText.Keyed("Tools.Glue.Bake.NotReady", "Can't bake yet").Resolve(),
                LocaleText.Keyed("Tools.Glue.Bake.NotReady.Detail", "Some of its meshes aren't loaded").Resolve());
            return false;
        }
        if (pieces.Count == 0)
        {
            ToolNotice.Say(world, LocaleText.Keyed("Tools.Glue.Bake.Nothing", "Nothing to bake").Resolve(),
                LocaleText.Keyed("Tools.Glue.Bake.Nothing.Detail", "There are no meshes showing on it").Resolve());
            return false;
        }

        _baking = true;
        world.StartCoroutine(AfterSave(job, Task.Run(() => MeshBake.SaveAsync(pieces, store))));
        return true;
    }

    // visible pieces only. an unloaded mesh fails the bake, or it would be lost
    private static void Gather(Slot slot, in float4x4 worldToBaked, List<MeshBake.Piece> pieces, ref int notReady)
    {
        if (slot.IsDestroyed || !slot.IsActive)
            return;
        foreach (var component in slot.Components)
        {
            if (component.IsDestroyed || !component.Enabled.Value)
                continue;
            if (component is MeshRenderer renderer && renderer.Mesh.Target != null)
            {
                var mesh = ConvexHullPointSource.GetMesh(renderer.Mesh.Target);
                if (mesh == null)
                    notReady++;
                else if (mesh.VertexCount > 0 && MeshBake.Copy(mesh, renderer, worldToBaked * slot.LocalToWorld) is { } piece)
                    pieces.Add(piece);
            }
            else if (component is SkinnedMeshRenderer skinned && (!skinned.MeshAsset.Value.IsNull || skinned.Vertices.Count > 0))
            {
                if (MeshBake.CopyPosed(skinned, worldToBaked) is { } piece)
                    pieces.Add(piece);
                else
                    notReady++;
            }
        }
        foreach (var child in slot.Children)
            Gather(child, worldToBaked, pieces, ref notReady);
    }

    private IEnumerator AfterSave(Job job, Task<MeshBake.Result> saving)
    {
        try
        {
            yield return saving;
            var world = World;
            if (saving.IsFaulted || saving.IsCanceled || saving.Result.Url == null)
            {
                string why = saving.IsFaulted ? saving.Exception?.GetBaseException().Message ?? string.Empty
                    : saving.IsCanceled ? string.Empty : saving.Result.Error;
                Logging.Logger.Warn($"GlueTool: bake of '{job.Root.Name.Value}' failed: {why}");
                ToolNotice.Say(world, LocaleText.Keyed("Tools.Glue.Bake.Failed", "Bake failed").Resolve(), why);
                yield break;
            }
            if (world == null || world.IsDisposed || world.IsDestroyed || PermissionEngine.IsGateOpenOnThisThread || WorldConfigEdit.IsOpen)
                yield break;
            Finish(job, saving.Result);
        }
        finally
        {
            _baking = false;
        }
    }

    private void Finish(Job job, MeshBake.Result result)
    {
        var root = job.Root;
        if (root.IsDestroyed || job.Parent.IsDestroyed)
            return;
        var baked = TryAddSlot(job.Parent, root.Name.Value + " (Baked)");
        if (baked == null)
            return;

        bool built = Guarded(() =>
        {
            baked.LocalPosition.Value = job.Position;
            baked.LocalRotation.Value = job.Rotation;
            baked.LocalScale.Value = float3.One;
            baked.ActiveSelf.Value = root.ActiveSelf.Value;
            baked.Persistent.Value = root.Persistent.Value;
            baked.Tag.Value = root.Tag.Value;

            var provider = baked.AttachComponent<MeshProvider>();
            provider.URL.Value = new System.Uri(result.Url!);
            var renderer = baked.AttachComponent<MeshRenderer>();
            renderer.Mesh.Target = provider;
            foreach (var material in result.Materials)
                renderer.Materials.Add(material!);

            var grabbable = root.GetComponentInChildren<Grabbable>();
            if (grabbable == null && !job.AlwaysGrabbable)
                return;
            var made = baked.AttachComponent<Grabbable>();
            if (grabbable != null)
            {
                made.CopyValues(grabbable);
                made.GrabberRef.Target = null!;
            }
            else
            {
                made.Scalable.Value = true;
            }
            var collider = baked.AttachComponent<MeshCollider>();
            collider.Mesh.Target = provider;
            bool stops = false;
            foreach (var existing in root.GetComponentsInChildren<Collider>())
                stops |= existing.CharacterSolid.Value;
            collider.CharacterSolid.Value = stops;
            if (root.GetComponent<ObjectRoot>() != null)
                baked.AttachComponent<ObjectRoot>();
        });
        if (!built)
        {
            Guarded(() => baked.Destroy());
            return;
        }

        // created first, an undo restores the objects assets out of the baked slot before that slot is parked
        var description = UndoLocale.BakeMeshes(root.Name.Value);
        bool replaced;
        using (BeginUndoBatch(description))
        {
            RecordUndo(SlotExistenceUndoBatch.Created(World, new[] { baked }, description));
            replaced = Guarded(() =>
            {
                var gone = UndoManager != null ? PreserveAssetsUndoBatch.Perform(root, baked) : null;
                if (gone != null)
                    RecordUndo(gone);
                else
                    root.DestroyPreservingAssets(baked);
            });
        }
        if (!replaced)
            return;

        if (job.Marked is { } made)
            baked.AttachComponent<PackageMark>().Write(made.Maker, made.Name);
        if (job.ResealForOwner && !ItemSeals.IsCovered(baked))
            ItemSeals.Protect(baked);
        if (job.Card is { IsDestroyed: false } card)
            Guarded(() => card.Destroy());
        ScriptDrawingLayer.For(World!).AddFlash(baked, BakedFlash, FlashSeconds, meshes: true, colliders: false, hidden: false, follow: true);
    }
}
