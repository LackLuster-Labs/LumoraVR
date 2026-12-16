// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Collections.Generic;
using Lumora.Core.Components.Avatar;
using Lumora.Core.Math;

namespace Lumora.Core.Components;

// the rest pose placed where the model stands in the world. limits count from it, so a model caught mid animation
// still gets elbows that bend the right way
internal sealed class RagdollRest
{
    private readonly Slot _model;
    private readonly Dictionary<Slot, (float3 Position, floatQ Rotation, float3 Scale)> _local = new();
    private readonly Dictionary<Slot, (float3 Position, floatQ Rotation, float3 Scale)> _world = new();

    public RagdollRest(Slot model)
    {
        _model = model;
        foreach (var skeleton in model.GetComponentsInChildren<SkeletonBuilder>())
            Read(skeleton);
    }

    private void Read(SkeletonBuilder skeleton)
    {
        int count = skeleton.BoneCount;
        if (!skeleton.IsBuilt.Value || skeleton.BoneSlots.Count != count || skeleton.RestPoseTransforms.Count != count)
            return;
        bool parents = skeleton.RestPoseParents.Count == count;
        for (int i = 0; i < count; i++)
        {
            if (skeleton.BoneSlots[i] is not { IsDestroyed: false } bone)
                continue;
            // reparented since the rest pose was stored, so that rest is in the wrong parent space and no bloody use here
            if (parents && !ReferenceEquals(Above(bone, skeleton), skeleton.RestPoseParents[i] is >= 0 and var at && at < count ? skeleton.BoneSlots[at] : null))
                continue;
            var rest = skeleton.RestPoseTransforms[i];
            if (!rest.IsFinite)
                continue;
            rest.Decompose(out var position, out var rotation, out var scale);
            _local[bone] = (position, rotation, scale);
        }
    }

    private static Slot? Above(Slot bone, SkeletonBuilder skeleton)
    {
        for (var slot = bone.Parent; slot != null; slot = slot.Parent)
        {
            for (int i = 0; i < skeleton.BoneSlots.Count; i++)
            {
                if (ReferenceEquals(skeleton.BoneSlots[i], slot))
                    return slot;
            }
        }
        return null;
    }

    private (float3 Position, floatQ Rotation, float3 Scale) World(Slot slot)
    {
        if (_world.TryGetValue(slot, out var known))
            return known;
        (float3 Position, floatQ Rotation, float3 Scale) pose;
        if (ReferenceEquals(slot, _model) || slot.Parent == null)
            pose = (slot.GlobalPosition, slot.GlobalRotation, slot.GlobalScale);
        else
        {
            var above = World(slot.Parent);
            var local = _local.TryGetValue(slot, out var rest) ? rest : (slot.LocalPosition.Value, slot.LocalRotation.Value, slot.LocalScale.Value);
            pose = (above.Position + above.Rotation * (above.Scale * local.Item1), (above.Rotation * local.Item2).Normalized, above.Scale * local.Item3);
        }
        _world[slot] = pose;
        return pose;
    }

    public float3 Position(Slot bone) => World(bone).Position;

    public floatQ Rotation(Slot bone) => World(bone).Rotation;
}
