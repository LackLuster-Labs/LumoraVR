// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Linq;
using Lumora.Core.Components;
using Lumora.Core.Math;

namespace Lumora.Core.Assets.Interop.Unity;

public static partial class UnityAvatarBuilder
{
    private static void PrepareSkinMerges(Slot model, Dictionary<Slot, Slot> fold)
    {
        var renderers = model.GetComponentsInChildren<SkinnedMeshRenderer>().ToList();
        foreach (var bone in fold.Keys.ToList())
        {
            if (!bone.LocalTransform.IsFinite || renderers.Any(r => !CanRemapBone(r, bone)))
                fold.Remove(bone);
        }
        foreach (var renderer in renderers)
        {
            var skeleton = renderer.Skeleton.Target;
            if (skeleton == null)
                continue;
            var existing = new HashSet<string>(StringComparer.Ordinal);
            foreach (var binding in renderer.BoneBindings)
            {
                existing.Add(binding.SourceName.Value);
                if (binding.Bone.Target is not { } source || !fold.TryGetValue(source, out var target))
                    continue;
                binding.Correction.Value = source.LocalTransform * binding.Correction.Value;
                binding.Bone.Target = target;
            }
            int count = System.Math.Min(skeleton.BoneNames.Count, skeleton.BoneSlots.Count);
            for (int i = 0; i < count; i++)
            {
                var source = skeleton.BoneSlots[i];
                string name = skeleton.BoneNames[i];
                if (source == null || !fold.TryGetValue(source, out var target) || existing.Contains(name))
                    continue;
                // destination * correction * bind must still skin exactly where the removed copy did - xlinka
                renderer.RemapBone(name, target, source.LocalTransform);
            }
        }
    }

    private static bool CanRemapBone(SkinnedMeshRenderer renderer, Slot bone)
    {
        var skeleton = renderer.Skeleton.Target;
        bool used = renderer.Bones.Any(b => ReferenceEquals(b, bone))
            || renderer.BoneBindings.Any(b => ReferenceEquals(b.Bone.Target, bone))
            || skeleton != null && skeleton.BoneSlots.Any(b => ReferenceEquals(b, bone));
        if (!used)
            return true;
        if (skeleton == null || renderer.MeshAsset.Value.IsNull || !HasUniqueBoneNames(skeleton))
            return false;
        foreach (var binding in renderer.BoneBindings)
            if (ReferenceEquals(binding.Bone.Target, bone) && !(bone.LocalTransform * binding.Correction.Value).IsFinite)
                return false;
        bool named = false;
        int count = System.Math.Min(skeleton.BoneNames.Count, skeleton.BoneSlots.Count);
        for (int i = 0; i < count; i++)
            named |= ReferenceEquals(skeleton.BoneSlots[i], bone);
        return named;
    }

    private static bool HasUniqueBoneNames(SkeletonBuilder skeleton)
    {
        var names = new HashSet<string>(StringComparer.Ordinal);
        if (skeleton.BoneNames.Count != skeleton.BoneSlots.Count)
            return false;
        foreach (string name in skeleton.BoneNames)
            if (string.IsNullOrEmpty(name) || !names.Add(name))
                return false;
        return true;
    }

    private static void ShareSkinBones(SkinnedMeshRenderer renderer, SkeletonBuilder source, SkeletonBuilder target)
    {
        var existing = new HashSet<string>(renderer.BoneBindings.Select(b => b.SourceName.Value), StringComparer.Ordinal);
        for (int i = 0; i < source.BoneNames.Count && i < source.BoneSlots.Count; i++)
        {
            string name = source.BoneNames[i];
            if (source.BoneSlots[i] is { IsDestroyed: false } bone && !existing.Contains(name))
                renderer.RemapBone(name, bone, float4x4.Identity);
        }
        renderer.Skeleton.Target = target;
    }
}
