// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Collections.Generic;
using Lumora.Core;
using Lumora.Core.Assets;
using Lumora.Core.Components.Avatar.IK;
using Lumora.Core.Input;
using Lumora.Core.Math;
using LumoraMeshes = Lumora.Core.Components.Meshes;

namespace Lumora.Core.Components.Avatar;

// collider + grab on each bone, grabbing reparents the bone to the hand so the limb follows. these handles get stripped on Create
public static class AvatarRigSetup
{
    private const string HandleName = "_PoseHandle";

    // bone -> next joint down the chain, orients the bone cylinder
    private static readonly (BodyNode bone, BodyNode child)[] BoneSegments =
    {
        (BodyNode.Hips, BodyNode.Spine),
        (BodyNode.Spine, BodyNode.Head),
        (BodyNode.LeftUpperArm, BodyNode.LeftLowerArm),
        (BodyNode.LeftLowerArm, BodyNode.LeftHand),
        (BodyNode.RightUpperArm, BodyNode.RightLowerArm),
        (BodyNode.RightLowerArm, BodyNode.RightHand),
        (BodyNode.LeftUpperLeg, BodyNode.LeftLowerLeg),
        (BodyNode.LeftLowerLeg, BodyNode.LeftFoot),
        (BodyNode.RightUpperLeg, BodyNode.RightLowerLeg),
        (BodyNode.RightLowerLeg, BodyNode.RightFoot),
    };

    private static readonly (BodyNode bone, BodyNode child)[] FingerSegments = BuildFingerSegments();

    private static (BodyNode, BodyNode)[] BuildFingerSegments()
    {
        var chains = new[]
        {
            (BodyNode.LeftThumb_Metacarpal, BodyNode.LeftThumb_Tip),
            (BodyNode.LeftIndexFinger_Metacarpal, BodyNode.LeftIndexFinger_Tip),
            (BodyNode.LeftMiddleFinger_Metacarpal, BodyNode.LeftMiddleFinger_Tip),
            (BodyNode.LeftRingFinger_Metacarpal, BodyNode.LeftRingFinger_Tip),
            (BodyNode.LeftPinky_Metacarpal, BodyNode.LeftPinky_Tip),
            (BodyNode.RightThumb_Metacarpal, BodyNode.RightThumb_Tip),
            (BodyNode.RightIndexFinger_Metacarpal, BodyNode.RightIndexFinger_Tip),
            (BodyNode.RightMiddleFinger_Metacarpal, BodyNode.RightMiddleFinger_Tip),
            (BodyNode.RightRingFinger_Metacarpal, BodyNode.RightRingFinger_Tip),
            (BodyNode.RightPinky_Metacarpal, BodyNode.RightPinky_Tip),
        };
        var pairs = new List<(BodyNode, BodyNode)>();
        foreach (var (start, end) in chains)
            for (var node = start; node < end; node++)
                pairs.Add((node, node + 1));
        return pairs.ToArray();
    }

    // joint ball sized to its bone, one fixed radius turns a hand into a clump
    // clamped so a tiny bone stays visible and grabbable and a long one doesn't grow a beach ball -xlinka
    private static float JointRadius(float boneLength)
        => System.Math.Clamp(boneLength * 0.16f, 0.006f, 0.03f);

    // idempotent, returns the count added
    public static int SetupPoseHandles(HumanoidRig rig)
    {
        if (rig == null || rig.IsDestroyed)
            return 0;

        var childOf = new Dictionary<BodyNode, BodyNode>();
        foreach (var segment in BoneSegments)
            childOf[segment.bone] = segment.child;

        int count = 0;
        foreach (var node in HumanoidRig.RequiredBones)
            count += AddHandle(rig, node, childOf, finger: false) ? 1 : 0;

        var fingerChildOf = new Dictionary<BodyNode, BodyNode>();
        foreach (var segment in FingerSegments)
            fingerChildOf[segment.bone] = segment.child;
        foreach (var node in fingerChildOf.Keys)
            count += AddHandle(rig, node, fingerChildOf, finger: true) ? 1 : 0;

        return count;
    }

    private static bool AddHandle(HumanoidRig rig, BodyNode node, Dictionary<BodyNode, BodyNode> childOf, bool finger)
    {
        var bone = rig.TryGetBone(node);
        if (bone == null || bone.IsDestroyed)
            return false;

        float radius = JointRadius(BoneLength(rig, bone, node, childOf));

        // collider matches the visible ball
        // fingers sit inside the hands reach so they outrank it, hovering a knuckle poses the knuckle not the whole arm -xlinka
        if (bone.GetComponent<Grabbable>() == null)
        {
            bone.AttachComponent<SphereCollider>().Radius.Value = radius;
            var grab = bone.AttachComponent<Grabbable>();
            grab.GrabPriority.Value = finger ? 6 : 5;        // beat a whole-model grab when hovering a bone
            grab.InteractionPriority.Value = finger ? 6 : 5;
        }

        if (bone.FindChild(HandleName, recursive: false) == null)
            AddBoneVisual(rig, bone, node, childOf, radius);

        return true;
    }

    private static float BoneLength(HumanoidRig rig, Slot bone, BodyNode node, Dictionary<BodyNode, BodyNode> childOf)
    {
        if (!childOf.TryGetValue(node, out var childNode))
            return 0.12f;
        var child = rig.TryGetBone(childNode);
        if (child == null || child.IsDestroyed)
            return 0.12f;
        float length = bone.GlobalPointToLocal(child.GlobalPosition).Length;
        return length > 0.0005f ? length : 0.12f;
    }

    public static void RemovePoseHandles(HumanoidRig rig)
    {
        if (rig == null || rig.IsDestroyed)
            return;

        var nodes = new List<BodyNode>(HumanoidRig.RequiredBones);
        foreach (var segment in FingerSegments)
        {
            nodes.Add(segment.bone);
            nodes.Add(segment.child);
        }
        foreach (var node in nodes)
        {
            var bone = rig.TryGetBone(node);
            if (bone == null || bone.IsDestroyed)
                continue;
            bone.GetComponent<Grabbable>()?.Destroy();
            bone.GetComponent<SphereCollider>()?.Destroy();
            bone.FindChild(HandleName, recursive: false)?.Destroy();
        }
    }

    // joint ball plus a shaft cylinder to the child joint, overlay material so it shows through the skin
    private static void AddBoneVisual(HumanoidRig rig, Slot bone, BodyNode node, Dictionary<BodyNode, BodyNode> childOf, float radius)
    {
        var handle = bone.AddSlot(HandleName);   // sits at the bone origin = the joint

        var material = handle.AttachComponent<OverlayUnlitMaterial>();
        var color = BoneColor(node);
        material.FrontTintColor.Value = color;
        material.BehindTintColor.Value = color;
        material.UseVertexColor.Value = false;
        material.BlendMode.Value = BlendMode.Alpha;

        var joint = handle.AttachComponent<LumoraMeshes.SphereMesh>();
        joint.Radius.Value = radius;
        joint.Segments.Value = radius < 0.012f ? 8 : 12;
        joint.Rings.Value = radius < 0.012f ? 6 : 8;
        var jointRenderer = handle.AttachComponent<MeshRenderer>();
        jointRenderer.Mesh.Target = joint;
        jointRenderer.Material.Target = material;

        // leaf bones (hands, feet, head ends) get just the ball
        Slot childBone = childOf.TryGetValue(node, out var childNode) ? rig.TryGetBone(childNode) : null!;
        if (childBone == null || childBone.IsDestroyed)
            return;

        float3 tipLocal = bone.GlobalPointToLocal(childBone.GlobalPosition);
        float length = tipLocal.Length;
        if (length <= 0.001f)
            return;

        var shaft = handle.AddSlot("Shaft");
        shaft.LocalPosition.Value = tipLocal * 0.5f;
        shaft.LocalRotation.Value = FabrikSolver.FromToRotation(float3.Up, tipLocal.Normalized);
        var cylinder = shaft.AttachComponent<LumoraMeshes.CylinderMesh>();
        cylinder.Radius.Value = radius * 0.55f;
        cylinder.Height.Value = length;
        cylinder.Segments.Value = 8;
        var shaftRenderer = shaft.AttachComponent<MeshRenderer>();
        shaftRenderer.Mesh.Target = cylinder;
        shaftRenderer.Material.Target = material;
    }

    // left cyan, right orange, spine/head/hips green
    private static colorHDR BoneColor(BodyNode node)
    {
        var name = node.ToString();
        if (name.StartsWith("Left"))
            return new colorHDR(0.25f, 0.7f, 1f, 0.8f);
        if (name.StartsWith("Right"))
            return new colorHDR(1f, 0.45f, 0.3f, 0.8f);
        return new colorHDR(0.6f, 0.85f, 0.55f, 0.8f);
    }
}
