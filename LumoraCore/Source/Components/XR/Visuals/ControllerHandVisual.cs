// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Lumora.Core.Assets;
using Lumora.Core.Components.Meshes;
using Lumora.Core.Input;
using Lumora.Core.Math;
using Lumora.Script;
using LumoraLogger = Lumora.Core.Logging.Logger;

namespace Lumora.Core.Components;

// attach to the same slot as a TrackedDevicePositioner and set HandSide before the component reaches OnStart
[ComponentCategory("Users")]
public sealed class ControllerHandVisual : Component
{
    // SYNC FIELDS

    public readonly Sync<Chirality> HandSide = null!;

    // metres
    [Quantity(typeof(DistanceKind))]
    public readonly Sync<float> JointRadius = null!;

    // metres
    [Quantity(typeof(DistanceKind))]
    public readonly Sync<float> BoneRadius = null!;

    // scales both the controller-relative rest pose and the mesh thickness
    public readonly Sync<float> HandScale = null!;

    // INNER TYPES

    private readonly struct JointEntry
    {
        public readonly BodyNode Node;
        public readonly Slot     VisualSlot;
        public JointEntry(BodyNode node, Slot slot) { Node = node; VisualSlot = slot; }
    }

    private readonly struct BoneEntry
    {
        public readonly BodyNode NodeA;
        public readonly BodyNode NodeB;
        public BoneEntry(BodyNode a, BodyNode b) { NodeA = a; NodeB = b; }
    }

    // PRIVATE STATE

    private Slot         _handSkeletonRoot = null!;
    private PBS_Metallic _handMaterial = null!;
    private HandSkeletonMesh _skeletonMesh = null!;
    private List<JointEntry> _joints = null!;
    private List<BoneEntry>  _bones = null!;
    private Dictionary<BodyNode, float3> _restPoseLocalPositions = null!;

    // per-frame pose for the mesh, skeleton root local space, sized once
    private float3[] _poseJoints = Array.Empty<float3>();
    private float[] _poseRadii = Array.Empty<float>();
    private (int a, int b)[] _poseBones = Array.Empty<(int, int)>();
    private Dictionary<BodyNode, int> _jointIndex = null!;
    // per joint = placed this frame, per bone = its two joints
    private bool[] _placed = Array.Empty<bool>();
    private (int a, int b)[] _boneJoints = Array.Empty<(int, int)>();

    // FINGER TOPOLOGY

    // thumb has no Intermediate segment, the other fingers have five
    private static readonly FingerType[] AllFingers = new[]
    {
        FingerType.Thumb,
        FingerType.Index,
        FingerType.Middle,
        FingerType.Ring,
        FingerType.Pinky,
    };

    private static readonly FingerSegmentType[] ThumbSegments = new[]
    {
        FingerSegmentType.Metacarpal,
        FingerSegmentType.Proximal,
        FingerSegmentType.Distal,
        FingerSegmentType.Tip,
    };

    private static readonly FingerSegmentType[] FingerSegments = new[]
    {
        FingerSegmentType.Metacarpal,
        FingerSegmentType.Proximal,
        FingerSegmentType.Intermediate,
        FingerSegmentType.Distal,
        FingerSegmentType.Tip,
    };

    // LIFECYCLE

    public override void OnInit()
    {
        base.OnInit();
        HandSide.Value    = Chirality.Right;
        JointRadius.Value = 0.0105f;
        BoneRadius.Value  = 0.0065f;
        HandScale.Value   = 1.12f;
    }

    public override void OnStart()
    {
        base.OnStart();
        _joints = new List<JointEntry>();
        _bones  = new List<BoneEntry>();
        _jointIndex = new Dictionary<BodyNode, int>(32);
        _restPoseLocalPositions = BuildRestPoseLocalPositions(HandSide.Value, HandScale.Value);
        BuildHandSkeleton();
        RefreshVisuals();
        LumoraLogger.Debug($"ControllerHandVisual: Initialized for {HandSide.Value} hand on '{Slot.SlotName.Value}'");
    }

    public override void OnUpdate(float delta)
    {
        base.OnUpdate(delta);
        // own hand behind another world holds where it was, the devices are in the world in front -xlinka
        if (Slot.IsUnderLocalUser && World is { TakesLiveTracking: false })
            return;
        RefreshVisuals();
    }

    public Slot? TryGetJointSlot(BodyNode node)
    {
        var joints = _joints;
        if (joints == null)
            return null;

        for (int i = 0; i < joints.Count; i++)
        {
            if (joints[i].Node != node)
                continue;
            var slot = joints[i].VisualSlot;
            return slot != null && !slot.IsDestroyed ? slot : null;
        }
        return null;
    }

    public override void OnDestroy()
    {
        // child slots die with the parent, only drop the list refs
        _joints = null!;
        _bones  = null!;
        _jointIndex = null!;
        _skeletonMesh = null!;
        _restPoseLocalPositions = null!;
        base.OnDestroy();
    }

    // VISUAL CONSTRUCTION

    private void BuildHandSkeleton()
    {
        _handSkeletonRoot = Slot.AddLocalSlot("HandSkeleton");

        // one material shared by every joint sphere and bone cylinder
        var matSlot = _handSkeletonRoot.AddSlot("HandSkeletonMaterial");
        _handMaterial = matSlot.AttachComponent<PBS_Metallic>();
        _handMaterial.AlbedoColor.Value   = new colorHDR(0.82f, 0.82f, 0.86f, 1f);
        _handMaterial.EmissiveColor.Value = new colorHDR(0.06f, 0.06f, 0.10f, 1f);
        _handMaterial.Metallic.Value      = 0.25f;
        _handMaterial.Smoothness.Value    = 0.55f;
        _handMaterial.RenderQueue.Value   = 60;

        _skeletonMesh = _handSkeletonRoot.AttachComponent<HandSkeletonMesh>();
        var renderer = _handSkeletonRoot.AttachComponent<MeshRenderer>();
        renderer.Mesh.Target     = _skeletonMesh;
        renderer.Material.Target = _handMaterial;
        renderer.SortingOrder.Value = 60;

        Chirality side    = HandSide.Value;
        float scale = MathF.Max(HandScale.Value, 0.2f);
        float     jRadius = JointRadius.Value * scale;
        float     bRadius = BoneRadius.Value * scale;

        BodyNode palmNode = side == Chirality.Left ? BodyNode.LeftPalm : BodyNode.RightPalm;

        CreateJointVisual(palmNode, jRadius);

        foreach (var finger in AllFingers)
        {
            BodyNode[] nodes = GetFingerNodes(finger, side);

            foreach (var node in nodes)
                CreateJointVisual(node, jRadius);

            CreateBoneVisual(palmNode, nodes[0], bRadius);

            for (int i = 0; i < nodes.Length - 1; i++)
                CreateBoneVisual(nodes[i], nodes[i + 1], bRadius);
        }

        _poseJoints = new float3[_joints.Count];
        _poseRadii = new float[_joints.Count];
        for (int i = 0; i < _joints.Count; i++)
            _poseRadii[i] = jRadius;
        _poseBones = new (int, int)[_bones.Count];
        _placed = new bool[_joints.Count];
        _boneJoints = new (int, int)[_bones.Count];
        for (int i = 0; i < _bones.Count; i++)
        {
            _boneJoints[i] = (_jointIndex.TryGetValue(_bones[i].NodeA, out int a) ? a : -1,
                _jointIndex.TryGetValue(_bones[i].NodeB, out int b) ? b : -1);
        }

        _handSkeletonRoot.ActiveSelf.Value = true;
    }

    private void CreateJointVisual(BodyNode node, float radius)
    {
        var slot = _handSkeletonRoot.AddSlot($"Joint_{node}");
        _jointIndex[node] = _joints.Count;
        _joints.Add(new JointEntry(node, slot));
    }

    private void CreateBoneVisual(BodyNode nodeA, BodyNode nodeB, float radius)
    {
        _bones.Add(new BoneEntry(nodeA, nodeB));
    }

    // PER-FRAME UPDATE

    private void RefreshVisuals()
    {
        // built behind another world it starts on the rest pose, the devices are placed in the world in front
        var input = Slot.IsUnderLocalUser && World is { TakesLiveTracking: true } ? Engine.Current?.InputInterface : null;
        var root = _handSkeletonRoot;
        bool rooted = root != null && !root.IsDestroyed && _poseJoints.Length == _joints.Count && _placed.Length == _joints.Count;

        // rest pose joints compute under the root, through world space the rounding rewrites slot and mesh every
        // frame like shit
        // place = rest offset / controller scale, only while the root sits on the controller and the scale is even -xlinka
        float3 scale = Slot.GlobalScale;
        bool atRest = rooted && root!.LocalPosition.Value == float3.Zero && root.LocalRotation.Value == floatQ.Identity
            && root.LocalScale.Value == float3.One && scale.x == scale.y && scale.y == scale.z;

        // tracked node poses first, controller-relative rest pose when tracking is missing
        for (int i = 0; i < _joints.Count; i++)
        {
            var joint = _joints[i];
            if (rooted)
                _placed[i] = false;
            if (joint.VisualSlot == null || joint.VisualSlot.IsDestroyed)
                continue;

            var device = input?.GetBodyNode(joint.Node);
            if (device != null && device.IsTracking)
            {
                var world = device.Position;
                joint.VisualSlot.GlobalPosition = world;
                if (rooted)
                    _poseJoints[i] = root!.GlobalPointToLocal(world);
            }
            else if (atRest)
            {
                var local = (_restPoseLocalPositions.TryGetValue(joint.Node, out var rest) ? rest : float3.Zero) / scale;
                joint.VisualSlot.LocalPosition.Value = local;
                _poseJoints[i] = local;
            }
            else
            {
                var world = GetFallbackJointWorldPosition(joint.Node);
                joint.VisualSlot.GlobalPosition = world;
                if (rooted)
                    _poseJoints[i] = root!.GlobalPointToLocal(world);
            }

            if (!joint.VisualSlot.ActiveSelf.Value)
                joint.VisualSlot.ActiveSelf.Value = true;
            if (rooted)
                _placed[i] = true;
        }

        // whole pose goes to the one mesh. the default hand gets disposed when an avatar is equipped over the hands
        // this can still bloody run for a frame after that so skip a disposed mesh -xlinka
        var mesh = _skeletonMesh;
        if (mesh == null || mesh.IsDestroyed || !rooted)
            return;

        for (int i = 0; i < _joints.Count; i++)
        {
            if (!_placed[i])
                _poseJoints[i] = float3.Zero;
        }

        for (int i = 0; i < _boneJoints.Length; i++)
        {
            // a bone missing an end collapses to a point and stays in the index buffer, so a lost joint never forces
            // a topology rebuild
            var (a, b) = _boneJoints[i];
            bool ok = a >= 0 && b >= 0 && _placed[a] && _placed[b];
            _poseBones[i] = ok ? (a, b) : (-1, -1);
        }

        float bRadius = BoneRadius.Value * MathF.Max(HandScale.Value, 0.2f);
        mesh.SetPose(_poseJoints, _poseRadii, _poseBones, bRadius);
    }

    private float3 GetFallbackJointWorldPosition(BodyNode node)
    {
        if (_restPoseLocalPositions != null && _restPoseLocalPositions.TryGetValue(node, out var local))
        {
            return Slot.GlobalPosition + (Slot.GlobalRotation * local);
        }

        return Slot.GlobalPosition;
    }

    private static Dictionary<BodyNode, float3> BuildRestPoseLocalPositions(Chirality side, float scale)
    {
        static float3 MirrorForSide(float3 rightHandPos, Chirality chirality)
        {
            return chirality == Chirality.Left
                ? new float3(-rightHandPos.x, rightHandPos.y, rightHandPos.z)
                : rightHandPos;
        }

        static void AddChain(
            Dictionary<BodyNode, float3> map,
            Chirality chirality,
            FingerType finger,
            IReadOnlyList<float3> rightHandPoints)
        {
            FingerSegmentType[] segments = finger == FingerType.Thumb
                ? ThumbSegments
                : FingerSegments;

            for (int i = 0; i < segments.Length; i++)
            {
                BodyNode node = finger.ComposeFinger(segments[i], chirality);
                map[node] = MirrorForSide(rightHandPoints[i], chirality);
            }
        }

        var map = new Dictionary<BodyNode, float3>(32);
        float poseScale = MathF.Max(scale, 0.2f);
        BodyNode palmNode = side == Chirality.Left ? BodyNode.LeftPalm : BodyNode.RightPalm;
        map[palmNode] = MirrorForSide(new float3(0.0000f, -0.0150f, -0.0350f) * poseScale, side);

        AddChain(map, side, FingerType.Thumb, new[]
        {
            new float3(0.0240f, -0.0100f, -0.0320f) * poseScale,
            new float3(0.0360f, -0.0040f, -0.0430f) * poseScale,
            new float3(0.0440f,  0.0000f, -0.0560f) * poseScale,
            new float3(0.0500f,  0.0040f, -0.0680f) * poseScale,
        });

        AddChain(map, side, FingerType.Index, new[]
        {
            new float3(0.0160f, -0.0060f, -0.0480f) * poseScale,
            new float3(0.0170f, -0.0030f, -0.0670f) * poseScale,
            new float3(0.0180f,  0.0010f, -0.0850f) * poseScale,
            new float3(0.0190f,  0.0040f, -0.1030f) * poseScale,
            new float3(0.0200f,  0.0070f, -0.1190f) * poseScale,
        });

        AddChain(map, side, FingerType.Middle, new[]
        {
            new float3(0.0060f, -0.0060f, -0.0470f) * poseScale,
            new float3(0.0060f, -0.0020f, -0.0680f) * poseScale,
            new float3(0.0060f,  0.0020f, -0.0890f) * poseScale,
            new float3(0.0060f,  0.0060f, -0.1090f) * poseScale,
            new float3(0.0060f,  0.0100f, -0.1260f) * poseScale,
        });

        AddChain(map, side, FingerType.Ring, new[]
        {
            new float3(-0.0040f, -0.0070f, -0.0450f) * poseScale,
            new float3(-0.0050f, -0.0030f, -0.0640f) * poseScale,
            new float3(-0.0060f,  0.0000f, -0.0820f) * poseScale,
            new float3(-0.0070f,  0.0030f, -0.0990f) * poseScale,
            new float3(-0.0080f,  0.0060f, -0.1130f) * poseScale,
        });

        AddChain(map, side, FingerType.Pinky, new[]
        {
            new float3(-0.0140f, -0.0090f, -0.0410f) * poseScale,
            new float3(-0.0160f, -0.0060f, -0.0570f) * poseScale,
            new float3(-0.0180f, -0.0030f, -0.0720f) * poseScale,
            new float3(-0.0200f,  0.0000f, -0.0860f) * poseScale,
            new float3(-0.0220f,  0.0030f, -0.0980f) * poseScale,
        });

        return map;
    }

    // STATIC HELPERS

    // thumb is four nodes with no Intermediate, other fingers five
    private static BodyNode[] GetFingerNodes(FingerType finger, Chirality chirality)
    {
        FingerSegmentType[] segments = finger == FingerType.Thumb ? ThumbSegments : FingerSegments;
        var nodes = new BodyNode[segments.Length];
        for (int i = 0; i < segments.Length; i++)
            nodes[i] = finger.ComposeFinger(segments[i], chirality);
        return nodes;
    }
}
