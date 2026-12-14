// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Linq;
using Lumora.Core.Components;
using Lumora.Core.Components.Avatar;
using Lumora.Core.Logging;
using Lumora.Core.Math;
using Lumora.Core.Networking.Sync;

namespace Lumora.Core.Assets.Interop.Unity;

public static partial class UnityAvatarBuilder
{
    // links the outfit and records which outfit slots went onto which body slots
    private static void LinkAndRecord(ArmatureLink linker, NodeIndex nodes)
    {
        var before = new Dictionary<Slot, Slot?>();
        if (linker.Clothing.Target is { IsDestroyed: false } clothing)
        {
            foreach (var slot in clothing.GetDescendants(includeSelf: true))
                before[slot] = slot.Parent;
        }
        linker.LinkForImport();
        foreach (var (slot, parent) in before)
        {
            if (slot.IsDestroyed || slot.Parent is not { } now || ReferenceEquals(now, parent) || before.ContainsKey(now))
                continue;
            nodes.Linked.Add((slot, now));
            if (parent != null && !before.ContainsKey(parent))
                nodes.LeftBehind.Add(parent);
        }
    }

    private static void FoldLinkedBones(Slot model, NodeIndex nodes, UnityImportResult result)
    {
        var world = model.World;
        if (world == null || nodes.Linked.Count == 0)
            return;
        var fold = new Dictionary<Slot, Slot>();
        var linked = new HashSet<Slot>();
        foreach (var (bone, target) in nodes.Linked)
        {
            linked.Add(bone);
            if (Foldable(bone, target))
                fold[bone] = target;
        }
        nodes.Linked.Clear();
        int kept = 0;
        foreach (var slot in HeldBeyondSkinning(model, world, fold.Keys))
        {
            fold.Remove(slot);
            kept++;
        }
        int candidates = fold.Count;
        PrepareSkinMerges(model, fold);
        kept += candidates - fold.Count;
        result.LinkBonesMerged += fold.Count;
        result.LinkBonesKept += linked.Count - fold.Count;

        if (fold.Count > 0)
        {
            foreach (var (bone, target) in fold)
            {
                foreach (var child in bone.Children.ToList())
                    child.SetParent(target, preserveGlobalTransform: true);
            }
            var aims = new Dictionary<RefID, IWorldElement>(fold.Count);
            foreach (var (bone, target) in fold)
                aims[bone.ReferenceID] = target;
            world.ReplaceReferenceTargets(aims, clearIfIncompatible: false);
            foreach (var bone in fold.Keys)
            {
                if (!bone.IsDestroyed)
                    bone.Destroy();
            }
        }
        int parts = DrawPartsOnBody(model, world);
        var referenced = ReferencedSlots(world);
        foreach (var slot in nodes.LeftBehind.Distinct().ToList())
            DropIfEmpty(slot, model, referenced);
        nodes.LeftBehind.Clear();
        Logger.Log($"UnityPackage: {fold.Count} copy bones folded into the body's, {kept} kept for what holds them, {parts} parts drawn on the body's skeleton");
    }

    private static bool Foldable(Slot bone, Slot target)
    {
        if (bone.IsDestroyed || target.IsDestroyed || !ReferenceEquals(bone.Parent, target) || bone.ChildCount > 0
            || bone.LocalChildCount > 0 || !bone.ActiveSelf.Value)
            return false;
        // only the link that brought it may sit on it, and it goes with the bone, the link has done its job
        foreach (var component in bone.Components)
        {
            if (component is not ArmatureLink link || !ReferenceEquals(link.Clothing.Target, bone))
                return false;
        }
        if (Driven(bone.LocalPosition) || Driven(bone.LocalRotation) || Driven(bone.LocalScale) || Driven(bone.ActiveSelf))
            return false;
        return true;
    }

    private static bool Driven(ISyncMember member) => member is ILinkable { IsDriven: true };

    // held by a chain, constraint, switch or animation, these move independently so keep a slot
    private static List<Slot> HeldBeyondSkinning(Slot model, World world, IEnumerable<Slot> bones)
    {
        var watched = new HashSet<Slot>(bones);
        var held = new HashSet<Slot>();
        if (watched.Count == 0 || world.ReferenceController == null)
            return held.ToList();
        foreach (var entry in world.ReferenceController.AllObjects)
        {
            if (entry.Value is not ISyncRef reference || reference.Value.IsNull || Gone(reference))
                continue;
            var target = reference.RawTarget;
            var slot = target as Slot ?? SlotOfMember(target);
            if (slot == null || !watched.Contains(slot))
                continue;
            // a slots own refs, like a child pointing at its parent, follow the move
            var owner = OwnerOf(reference);
            if (owner is Slot)
                continue;
            if (target is Slot)
            {
                if (owner is Component skin && (owner is SkeletonBuilder || owner is SkinnedMeshRenderer)
                    && (ReferenceEquals(skin.Slot, model) || skin.Slot.IsDescendantOf(model)))
                    continue;
                if (owner is ArmatureLink link && ReferenceEquals(link.Slot, slot))
                    continue;
            }
            held.Add(slot);
        }
        return held.ToList();
    }

    private static int DrawPartsOnBody(Slot model, World world)
    {
        var body = model.GetComponent<SkeletonBuilder>();
        if (body == null || body.IsDestroyed)
            return 0;
        var bodyBones = new HashSet<Slot>();
        foreach (var bone in body.BoneSlots)
        {
            if (bone != null)
                bodyBones.Add(bone);
        }
        var renderers = model.GetComponentsInChildren<SkinnedMeshRenderer>();
        int parts = 0;
        foreach (var part in model.GetComponentsInChildren<SkeletonBuilder>())
        {
            if (ReferenceEquals(part, body) || part.IsDestroyed || !HasUniqueBoneNames(part) || !OnBody(part, bodyBones))
                continue;
            var drawn = renderers.Where(r => !r.IsDestroyed && ReferenceEquals(r.Skeleton.Target, part)).ToList();
            if (drawn.Count == 0 || drawn.Any(r => r.MeshAsset.Value.IsNull || r.Bones.Any(b => b != null && !bodyBones.Contains(b))))
                continue;
            var own = part.BoneSlots.Where(b => b != null && !b.IsDestroyed && !bodyBones.Contains(b)).Select(b => b!).ToList();
            foreach (var renderer in drawn)
                ShareSkinBones(renderer, part, body);
            parts++;
            if (Referenced(world, part))
                continue;
            part.Destroy();
            var referenced = ReferencedSlots(world);
            foreach (var bone in own)
                DropIfEmpty(bone, model, referenced);
        }
        return parts;
    }

    private static bool OnBody(SkeletonBuilder part, HashSet<Slot> bodyBones)
    {
        bool shared = false;
        for (int i = 0; i < part.BoneCount && i < part.BoneSlots.Count; i++)
        {
            var bone = part.BoneSlots[i];
            if (bone == null || bone.IsDestroyed)
                return false;
            if (bodyBones.Contains(bone))
            {
                shared = true;
                continue;
            }
            return false;
        }
        return shared;
    }

    private static void DropEmptyAdded(Slot model, NodeIndex nodes)
    {
        var world = model.World;
        if (world == null)
            return;
        var empty = model.GetDescendants().Where(s => !s.IsDestroyed && nodes.IsAdded(s) && Empty(s)).ToList();
        if (empty.Count == 0)
            return;
        var referenced = ReferencedSlots(world);
        foreach (var slot in empty)
            DropIfEmpty(slot, model, referenced);
    }

    private static bool Empty(Slot slot) => slot.ComponentCount == 0 && slot.ChildCount == 0 && slot.LocalChildCount == 0;

    // removes it, then its parent if that leaves the parent empty too, up to the model
    private static void DropIfEmpty(Slot slot, Slot model, HashSet<Slot> referenced)
    {
        var current = slot;
        while (current != null && !current.IsDestroyed && !ReferenceEquals(current, model) && current.IsDescendantOf(model)
               && Empty(current) && !referenced.Contains(current))
        {
            var parent = current.Parent;
            current.Destroy();
            current = parent;
        }
    }

    private static HashSet<Slot> ReferencedSlots(World world)
    {
        var referenced = new HashSet<Slot>();
        if (world.ReferenceController == null)
            return referenced;
        foreach (var entry in world.ReferenceController.AllObjects)
        {
            if (entry.Value is not ISyncRef reference || reference.Value.IsNull || Gone(reference) || OwnerOf(reference) is Slot)
                continue;
            var target = reference.RawTarget;
            if ((target as Slot ?? SlotOfMember(target)) is { } slot)
                referenced.Add(slot);
        }
        return referenced;
    }

    private static bool Referenced(World world, Component component)
    {
        if (world.ReferenceController == null)
            return true;
        foreach (var entry in world.ReferenceController.AllObjects)
        {
            if (entry.Value is not ISyncRef reference || reference.Value.IsNull || Gone(reference) || ReferenceEquals(OwnerOf(reference), component))
                continue;
            var target = reference.RawTarget;
            if (ReferenceEquals(target, component) || ReferenceEquals(WorkerOf(target), component))
                return true;
        }
        return false;
    }

    private static Slot? SlotOfMember(IWorldElement? element) => WorkerOf(element) as Slot;

    // slot or component owning a member, through any lists and records it sits in
    private static IWorldElement? WorkerOf(IWorldElement? element)
    {
        var node = (element as SyncElement)?.Parent;
        while (node is SyncElement inner)
            node = inner.Parent;
        return node;
    }

    private static IWorldElement? OwnerOf(ISyncRef reference) => WorkerOf(reference as IWorldElement);

    private static bool Gone(ISyncRef reference)
        => reference is SyncElement { IsDestroyed: true } || OwnerOf(reference) is Component { IsDestroyed: true } or Slot { IsDestroyed: true };
}
