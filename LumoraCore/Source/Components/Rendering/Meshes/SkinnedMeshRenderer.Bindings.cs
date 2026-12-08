// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Lumora.Core.Assets;
using Lumora.Core.Math;
using Lumora.Core.Networking.Sync;
using Lumora.Core.Phos;

namespace Lumora.Core.Components;

public partial class SkinnedMeshRenderer
{
    public readonly SyncList<MeshBoneBinding> BoneBindings = new();
    public int BoneBindingVersion => System.Threading.Volatile.Read(ref _boneBindingVersion);
    private int _boneBindingVersion;
    private sealed record BindingNameCache(int Version, BoneNameMatcher Names);
    private BindingNameCache? _bindingNames;
    private sealed record SkeletonBindingCache(SkeletonBuilder Skeleton, int Count, int Version,
        BoneNameMatcher Names, HashSet<Slot> Targets);
    private SkeletonBindingCache? _skeletonBindings;

    private void WatchBoneBindings()
    {
        BoneBindings.ElementsAdded += BindingsAdded;
        BoneBindings.ElementsRemoving += BindingsRemoving;
        BoneBindings.ElementsRemoved += BindingsRemoved;
        BindingsAdded(BoneBindings, 0, BoneBindings.Count);
    }

    private void BindingsAdded(SyncElementList<MeshBoneBinding> list, int index, int count)
    {
        for (int i = index; i < index + count; i++)
        {
            list[i].SourceName.Changed += BindingChanged;
            list[i].Bone.Changed += BindingChanged;
            list[i].Bone.OnTargetChange += BindingTargetChanged;
            list[i].Correction.Changed += BindingChanged;
        }
        BindingChanged(list);
    }

    private void BindingsRemoving(SyncElementList<MeshBoneBinding> list, int index, int count)
    {
        for (int i = index; i < index + count; i++)
        {
            list[i].SourceName.Changed -= BindingChanged;
            list[i].Bone.Changed -= BindingChanged;
            list[i].Bone.OnTargetChange -= BindingTargetChanged;
            list[i].Correction.Changed -= BindingChanged;
        }
    }

    private void BindingsRemoved(SyncElementList<MeshBoneBinding> list, int index, int count) => BindingChanged(list);

    private void UnwatchBoneBindings()
    {
        BindingsRemoving(BoneBindings, 0, BoneBindings.Count);
        BoneBindings.ElementsAdded -= BindingsAdded;
        BoneBindings.ElementsRemoving -= BindingsRemoving;
        BoneBindings.ElementsRemoved -= BindingsRemoved;
    }

    private void BindingChanged(object? _)
    {
        System.Threading.Interlocked.Increment(ref _boneBindingVersion);
        _bindingNames = null;
        _skeletonBindings = null;
        SkeletonChanged = true;
        RunApplyChanges();
    }

    private void BindingTargetChanged(SyncRef<Slot> reference) => BindingChanged(reference);

    private void SkeletonSlotsChanged(SyncRefList<Slot> slots) => BindingChanged(slots);

    private void WatchSkeletonNames(SyncFieldList<string> names, bool watch)
    {
        if (names.IsDestroyed)
            return;
        if (watch)
        {
            names.ElementsAdded += SkeletonNamesAdded;
            names.ElementsRemoving += SkeletonNamesRemoving;
            names.ElementsRemoved += SkeletonNamesRemoved;
            SkeletonNamesAdded(names, 0, names.Count);
        }
        else
        {
            SkeletonNamesRemoving(names, 0, names.Count);
            names.ElementsAdded -= SkeletonNamesAdded;
            names.ElementsRemoving -= SkeletonNamesRemoving;
            names.ElementsRemoved -= SkeletonNamesRemoved;
        }
    }

    private void SkeletonNamesAdded(SyncElementList<Sync<string>> names, int index, int count)
    {
        for (int i = index; i < index + count; i++)
            names[i].Changed += BindingChanged;
        BindingChanged(names);
    }

    private void SkeletonNamesRemoving(SyncElementList<Sync<string>> names, int index, int count)
    {
        for (int i = index; i < index + count; i++)
            names[i].Changed -= BindingChanged;
    }

    private void SkeletonNamesRemoved(SyncElementList<Sync<string>> names, int index, int count) => BindingChanged(names);

    private SkeletonBindingCache? SkeletonNames()
    {
        var skeleton = Skeleton.Target;
        if (skeleton == null || skeleton.IsDestroyed)
            return null;
        int version = BoneBindingVersion;
        var cached = _skeletonBindings;
        if (cached != null && ReferenceEquals(cached.Skeleton, skeleton) && cached.Count == skeleton.BoneCount && cached.Version == version)
            return cached;
        var names = new BoneNameMatcher();
        var targets = new HashSet<Slot>();
        for (int b = 0; b < skeleton.BoneNames.Count && b < skeleton.BoneSlots.Count; b++)
        {
            names.Add(skeleton.BoneNames[b], b);
            if (skeleton.BoneSlots[b] is { IsDestroyed: false } bone)
                targets.Add(bone);
        }
        cached = new SkeletonBindingCache(skeleton, skeleton.BoneCount, version, names, targets);
        _skeletonBindings = cached;
        return cached;
    }

    public bool TryGetBoneBinding(string? name, out Slot? bone, out float4x4 correction)
    {
        bone = null;
        correction = float4x4.Identity;
        if (BoneBindings.Count == 0 || string.IsNullOrEmpty(name))
            return false;
        int version = BoneBindingVersion;
        var cache = _bindingNames;
        if (cache == null || cache.Version != version)
        {
            var names = new BoneNameMatcher();
            for (int i = 0; i < BoneBindings.Count; i++)
                names.Add(BoneBindings[i].SourceName.Value, i);
            cache = new BindingNameCache(version, names);
            _bindingNames = cache;
        }
        if (!cache.Names.TryResolve(name, out int index, out _) || index >= BoneBindings.Count)
            return false;
        var binding = BoneBindings[index];
        var target = binding.Bone.Target;
        if (target == null || target.IsDestroyed || !binding.Correction.Value.IsFinite || SkeletonNames() is not { } skeleton
            || !skeleton.Targets.Contains(target))
            return false;
        bone = target;
        correction = binding.Correction.Value;
        return true;
    }

    public Slot? ResolveBone(PhosMesh mesh, int index)
    {
        string? name = mesh.GetBoneName(index);
        if (TryGetBoneBinding(name, out var remapped, out _))
            return remapped;
        var skeleton = Skeleton.Target;
        if (SkeletonNames() is { } names && names.Names.TryResolve(name, out int found, out _) && found < skeleton!.BoneSlots.Count)
            return skeleton.BoneSlots[found];
        return index >= 0 && index < Bones.Count ? Bones[index] : null;
    }

    public float4x4 BoneCorrection(PhosMesh mesh, int index)
        => TryGetBoneBinding(mesh.GetBoneName(index), out _, out var correction) ? correction : float4x4.Identity;

    public float4x4 BoneBindPose(PhosMesh mesh, int index) => BoneCorrection(mesh, index) * mesh.GetBoneBindPose(index);

    internal void RemapBone(string name, Slot target, float4x4 correction)
    {
        foreach (var binding in BoneBindings)
        {
            if (binding.SourceName.Value != name)
                continue;
            binding.Bone.Target = target;
            binding.Correction.Value = correction;
            return;
        }
        var added = BoneBindings.Add();
        added.SourceName.Value = name;
        added.Bone.Target = target;
        added.Correction.Value = correction;
    }
}
