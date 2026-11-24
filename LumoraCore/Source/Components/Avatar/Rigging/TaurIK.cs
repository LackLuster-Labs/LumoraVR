// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Lumora.Core.Components.Avatar.IK;
using Lumora.Core.Input;
using Lumora.Core.Math;
using Lumora.Script;
using LumoraLogger = Lumora.Core.Logging.Logger;

namespace Lumora.Core.Components.Avatar;

// Solve the quadruped body first, then solve the upper rig to its tracked targets; the upper torso takes body yaw but not pitch or roll. - xlinka
[ComponentCategory("Users/Avatar")]
[DefaultUpdateOrder(1000)]
public class TaurIK : QuadrupedIK
{
    public readonly SyncRef<HumanoidRig> UpperRig = new();

    [Group("Person")]
    public readonly Sync<float> HandIKWeight = new();
    // how far the head may lean off where the body stands before the body steps under it, 0 = a share of the spine
    [Quantity(typeof(DistanceKind))]
    public readonly Sync<float> LeanReach = new();
    // 0..1, how much of a lean past that the body follows
    public readonly Sync<float> BodyFollow = new();
    // turn threshold in radians and maximum turn rate in radians per second - xlinka
    [Quantity(typeof(AngleKind), "°")]
    public readonly Sync<float> TurnAngle = new();
    public readonly Sync<float> TurnSpeed = new();
    // share of the head's turn off the body the torso twists with
    public readonly Sync<float> TorsoTwist = new();

    private readonly SyncRef<Slot> _leftHandProxy = new();
    private readonly SyncRef<Slot> _rightHandProxy = new();
    private readonly SyncRef<Slot> _hipProxy = new();
    private readonly SyncRef<AvatarPoseDriver> _leftHandNode = new();
    private readonly SyncRef<AvatarPoseDriver> _rightHandNode = new();
    private readonly SyncRef<AvatarPoseDriver> _hipNode = new();

    private readonly TaurUpperSolver _upper = new();
    private readonly List<Slot> _driven = new();
    private readonly List<Slot> _upperBones = new();

    // hand bone pose off the controller in the hand bones frame at rest, position in bone units
    private struct Grip
    {
        public bool Valid;
        public float3 LocalPosition;
        public floatQ LocalRotation;
    }

    private Grip _leftGrip, _rightGrip;
    private float _leftWeight, _rightWeight;
    // a held tool lifts the hand even untracked, the desktop hold pose
    private Interaction.HandTool? _leftTool, _rightTool;
    private double _toolScanAt;

    public override void OnInit()
    {
        base.OnInit();
        HandIKWeight.Value = 1f;
        LeanReach.Value = 0f;
        BodyFollow.Value = 1f;
        TurnAngle.Value = 0.9f;
        TurnSpeed.Value = 3f;
        TorsoTwist.Value = 0.45f;
    }

    public override Slot? HeadBone => UpperRig.Target is { IsDestroyed: false } rig ? rig.TryGetBone(BodyNode.Head) : null;

    public override bool WearsHands => true;

    // the persons head cant come up to meet a body that sinks for its stride so a taur walks as tall as it stands
    protected override float MovingStandExtension(float idle) => idle;

    // Use head-height loss relative to rest chest height so crouching preserves the upper body's height. - xlinka
    protected override float CrouchRatio(float headAboveRoot, float standingEye)
        => 1f - (standingEye - headAboveRoot) / MathF.Max(Solver.RestChestStandHeight, 0.05f);

    public TaurUpperSolver Upper => _upper;

    private Slot? Junction => Rig.Target is { IsDestroyed: false } rig ? rig.TryGetBone(QuadNode.Chest) : null;

    // the users feet stand under the junction so foot trackers take the front legs and nothing tracks the rear pair
    protected override BodyNode PawBodyNode(QuadLimbId id) => id switch
    {
        QuadLimbId.FrontLeft => BodyNode.LeftFoot,
        QuadLimbId.FrontRight => BodyNode.RightFoot,
        _ => BodyNode.NONE,
    };

    internal override bool OwnsPoseDriver(AvatarPoseDriver driver)
        => base.OwnsPoseDriver(driver)
           || (driver != null && (ReferenceEquals(driver, _leftHandNode.Target) || ReferenceEquals(driver, _rightHandNode.Target)
                                  || ReferenceEquals(driver, _hipNode.Target)));

    protected override void OnEnsureProxies()
    {
        EnsureDriver(_leftHandProxy, _leftHandNode, "LeftHandProxy", BodyNode.LeftHand);
        EnsureDriver(_rightHandProxy, _rightHandNode, "RightHandProxy", BodyNode.RightHand);
        EnsureDriver(_hipProxy, _hipNode, "HipsProxy", BodyNode.Hips);
    }

    private void EnsureDriver(SyncRef<Slot> proxy, SyncRef<AvatarPoseDriver> node, string name, BodyNode bodyNode)
    {
        if (proxy.Target == null || proxy.Target.IsDestroyed)
            proxy.Target = Slot.AddSlot(name);
        if (node.Target == null || node.Target.IsDestroyed)
            node.Target = proxy.Target.AttachComponent<AvatarPoseDriver>();
        node.Target.Node.Value = bodyNode;
    }

    protected override void OnSetupTracking(UserRoot userRoot)
    {
        if (userRoot.LeftHandSlot != null && _leftHandNode.Target != null)
            EquipPoseNodeToBodySlot(userRoot.LeftHandSlot, _leftHandNode.Target);
        if (userRoot.RightHandSlot != null && _rightHandNode.Target != null)
            EquipPoseNodeToBodySlot(userRoot.RightHandSlot, _rightHandNode.Target);
    }

    // CAPTURE

    protected override void OnSolverCaptured(QuadrupedRig rig)
    {
        _driven.Clear();
        _driven.AddRange(Solver.DrivenBones);

        // a solver attached by hand has no person picked yet so the avatars own humanoid rig is the person
        var upper = UpperRig.Target ?? OwnParts.Component<HumanoidRig>(Slot);
        var junction = rig.TryGetBone(QuadNode.Chest);
        if (upper == null || upper.IsDestroyed || junction == null || !_upper.Initialize(upper, junction))
        {
            LumoraLogger.Warn("TaurIK: the person half did not capture, no spine from the junction to the head");
            return;
        }
        foreach (var bone in _upper.Bones)
            if (!_driven.Contains(bone))
                _driven.Add(bone);
        _leftGrip = MeasureGrip(upper, BodyNode.LeftHand, AvatarReferenceKind.LeftHandGrip, rightSide: false);
        _rightGrip = MeasureGrip(upper, BodyNode.RightHand, AvatarReferenceKind.RightHandGrip, rightSide: true);
    }

    private Grip MeasureGrip(HumanoidRig rig, BodyNode node, AvatarReferenceKind kind, bool rightSide)
    {
        var hand = rig.TryGetBone(node);
        if (hand == null || hand.IsDestroyed)
            return default;
        float3 position = default;
        floatQ rotation = floatQ.Identity;
        bool found = false;
        foreach (var point in OwnParts.Components<AvatarReferencePoint>(Slot))
        {
            if (point.Kind.Value != kind || point.Slot == null || point.Slot.IsDestroyed)
                continue;
            position = point.Slot.GlobalPosition;
            rotation = point.Slot.GlobalRotation;
            found = true;
            break;
        }
        if (!found)
        {
            var pose = AvatarCalibration.ComputeHandGrip(Slot, rig, rightSide);
            if (!pose.Valid)
                return default;
            position = Slot.LocalPointToGlobal(pose.LocalPosition);
            rotation = Slot.GlobalRotation * pose.LocalRotation;
        }
        floatQ bone = hand.GlobalRotation;
        float scale = MathF.Max(MathF.Abs(hand.GlobalScale.x), 1e-6f);
        return new Grip
        {
            Valid = true,
            LocalPosition = bone.Inverse * (position - hand.GlobalPosition) / scale,
            LocalRotation = (bone.Inverse * rotation).Normalized,
        };
    }

    protected override IReadOnlyList<Slot> AllDrivenBones => _driven.Count > 0 ? _driven : Solver.DrivenBones;

    protected override IEnumerable<Slot> PoseBones(QuadrupedRig rig)
    {
        var bones = new HashSet<Slot>(base.PoseBones(rig));
        var junction = rig.TryGetBone(QuadNode.Chest);
        if (UpperRig.Target is { IsDestroyed: false } upper && junction != null)
        {
            TaurUpperSolver.FindBones(upper, junction, _upperBones);
            bones.UnionWith(_upperBones);
        }
        return bones;
    }

    protected override void ResetPoseToRest()
    {
        base.ResetPoseToRest();
        _upper.ResetToDefaultPose();
    }

    protected override void ReturnPoseUntouched()
    {
        base.ReturnPoseUntouched();
        _upper.ResetToDefaultPose();
    }

    public override bool TryGetBodyMetrics(out float standHeight, out float bodyLength, out float width)
    {
        if (!base.TryGetBodyMetrics(out standHeight, out bodyLength, out width))
            return false;
        if (_upper.IsReady)
            standHeight = MathF.Max(standHeight, _upper.RestHeadPosition.y - Solver.EffectiveSoleY);
        return true;
    }

    // turn the lower body around the upper rigs junction - xlinka

    protected override bool PlacementReady => _upper.IsReady;
    protected override float PlacementReach => LeanReach.Value > 1e-4f ? LeanReach.Value : _upper.ChainReach * 0.3f;
    protected override float PlacementFollow => BodyFollow.Value;
    protected override float PlacementTurnAngle => TurnAngle.Value;
    protected override float PlacementTurnSpeed => TurnSpeed.Value;

    protected override bool TryGetPlacementRest(out float3 pivot, out float3 head)
    {
        pivot = _upper.RestJunctionPosition;
        head = _upper.RestHeadPosition;
        return _upper.IsReady;
    }

    // a hip tracker places the junction
    protected override bool TryGetPlacementTracker(out float3 position)
    {
        position = default;
        if (_hipNode.Target is not { IsTrackingAndActive: true, IsEquipped: true } || _hipProxy.Target is not { IsDestroyed: false } hip)
            return false;
        position = hip.GlobalPosition;
        return true;
    }

    // SOLVE

    protected override void OnFrameBegun()
    {
        if (_upper.IsReady && Rig.Target is { IsDestroyed: false } rig)
            _upper.BeginFrame(rig.BodyForward);
    }

    protected override void OnBodySolved(in QuadrupedIKSolver.HeadTarget head)
    {
        var rig = Rig.Target;
        if (!_upper.IsReady || rig == null || rig.IsDestroyed)
            return;
        bool headLive = head.Valid && HeadPoseDriver?.IsEquippedAndActive == true;
        var headTarget = new TaurUpperSolver.Target
        {
            Valid = headLive,
            Position = head.Position,
            Rotation = head.Rotation,
            Weight = headLive ? head.PositionWeight : 0f,
        };
        _upper.TorsoTwistShare = System.Math.Clamp(TorsoTwist.Value, 0f, 1f);
        _upper.Solve(headTarget, HandTarget(left: true), HandTarget(left: false), PlaceDirection(rig.BodyForward));
    }

    private TaurUpperSolver.Target HandTarget(bool left)
    {
        var proxy = (left ? _leftHandProxy : _rightHandProxy).Target;
        var driver = (left ? _leftHandNode : _rightHandNode).Target;
        var node = left ? BodyNode.LeftHand : BodyNode.RightHand;
        var grip = left ? _leftGrip : _rightGrip;
        var user = UserRoot.Target;

        Slot? source = driver?.IsEquippedAndActive == true ? proxy : user != null ? BodySlotFor(user, node) : null;
        bool tracked = user?.IsLocalUserRoot == true
            ? IsNodeTracked(Engine.Current?.InputInterface, node) || driver?.IsTrackingAndActive == true
            : driver?.IsTrackingAndActive == true;
        if (source == null || source.IsDestroyed)
            tracked = false;

        var tool = FindTool(left);
        float hold = tool != null && !tool.IsDestroyed ? System.Math.Clamp(tool.HoldWeight, 0f, 1f) : 0f;

        // eased both ways, a controller waking up swings the arm across instead of snapping it
        ref float weight = ref left ? ref _leftWeight : ref _rightWeight;
        float dt = MathF.Max(SolveDelta, 0f);
        float wanted = source == null || source.IsDestroyed ? 0f : MathF.Max(tracked ? 1f : 0f, hold);
        weight += (wanted - weight) * (1f - MathF.Exp(-dt * 8f));
        float given = weight * System.Math.Clamp(HandIKWeight.Value, 0f, 1f);
        tool?.ReportIKHandWeight(given);
        if (source == null || source.IsDestroyed)
            return default;

        float3 position = source.GlobalPosition;
        floatQ rotation = source.GlobalRotation;
        var hand = UpperRig.Target?.TryGetBone(node);
        if (grip.Valid && hand != null && !hand.IsDestroyed)
        {
            rotation = (rotation * grip.LocalRotation.Inverse).Normalized;
            position -= rotation * (grip.LocalPosition * MathF.Abs(hand.GlobalScale.x));
        }
        return new TaurUpperSolver.Target
        {
            Valid = true,
            Position = position,
            Rotation = rotation,
            Weight = given,
        };
    }

    private Interaction.HandTool? FindTool(bool left)
    {
        var tool = left ? _leftTool : _rightTool;
        if (tool is { IsDestroyed: false })
            return tool;
        double now = World?.Time.TotalTime ?? 0.0;
        var root = UserRoot.Target?.Slot;
        if (now < _toolScanAt || root == null || root.IsDestroyed)
            return null;
        _toolScanAt = now + 1.0;
        _leftTool = OwnParts.Component<Interaction.HandTool>(root, t => t.Side.Value == Chirality.Left);
        _rightTool = OwnParts.Component<Interaction.HandTool>(root, t => t.Side.Value == Chirality.Right);
        return left ? _leftTool : _rightTool;
    }

    // COLLIDERS

    public override void GenerateBodyColliders()
    {
        base.GenerateBodyColliders();
        var upper = UpperRig.Target;
        if (upper == null || upper.IsDestroyed || !_upper.IsReady)
            return;
        var head = upper.TryGetBone(BodyNode.Head);
        var neck = upper.TryGetBone(BodyNode.Neck);
        var spineBase = _upper.Bones.Count > 0 ? _upper.Bones[0] : null;
        AddCapsule(spineBase, neck ?? head, 0.3f);
        foreach (bool left in new[] { true, false })
        {
            var upperArm = upper.TryGetBone(left ? BodyNode.LeftUpperArm : BodyNode.RightUpperArm);
            var lowerArm = upper.TryGetBone(left ? BodyNode.LeftLowerArm : BodyNode.RightLowerArm);
            var hand = upper.TryGetBone(left ? BodyNode.LeftHand : BodyNode.RightHand);
            AddCapsule(upperArm, lowerArm, 0.16f);
            AddCapsule(lowerArm, hand, 0.14f);
        }
        if (head != null && !head.IsDestroyed && RemoveBodyCollider(head))
        {
            float radius = neck != null ? System.Math.Clamp(float3.Distance(head.GlobalPosition, neck.GlobalPosition), 0.06f, 0.14f) : 0.1f;
            float scale = MathF.Abs(head.GlobalScale.x);
            if (scale < 1e-4f)
                scale = 1f;
            var slot = head.AddSlot("BodyCollider");
            var sphere = slot.AttachComponent<SphereCollider>();
            sphere.Type.Value = Lumora.Core.Physics.ColliderType.Trigger;
            sphere.Radius.Value = radius / scale;
        }
    }

    // ATTACH

    // an existing QuadrupedRig here means taur, either a taur map or an animal the user picked
    public static bool LooksTaur(Slot avatarSlot, SkeletonBuilder skeleton, HumanoidRig? bipedRig)
    {
        var quad = OwnParts.Component<QuadrupedRig>(avatarSlot);
        return quad != null ? TaurBody.IsTaurMap(quad, bipedRig) : TaurBody.Looks(skeleton, bipedRig);
    }

    // null when the skeleton isn't a taur, the caller carries on unchanged
    public static TaurIK? AttachFor(Slot avatarSlot, SkeletonBuilder skeleton, HumanoidRig? bipedRig, AvatarForm? form)
    {
        if (avatarSlot == null || avatarSlot.IsDestroyed || bipedRig == null || bipedRig.IsDestroyed)
            return null;
        bool picked = form?.BodyType.Value == AvatarBodyType.Taur;
        var rig = OwnParts.Component<QuadrupedRig>(avatarSlot);
        bool fresh = rig == null;
        if (rig == null || !TaurBody.IsTaurMap(rig, bipedRig))
        {
            rig ??= avatarSlot.AttachComponent<QuadrupedRig>();
            if (!TaurBody.Populate(rig, skeleton, bipedRig, force: picked))
            {
                LumoraLogger.Warn("TaurIK: no person on four legs in this skeleton, the other solvers take it");
                if (fresh)
                    rig.Destroy();
                return null;
            }
        }
        Settle(form, AvatarBodyType.Taur);

        // switched off never deleted so a wrong guess fixed in the studio gets its own solver back
        foreach (var stray in OwnParts.Components<AvatarIK>(avatarSlot))
            if (stray.Enabled.Value)
                stray.Enabled.Value = false;
        foreach (var quad in OwnParts.Components<QuadrupedIK>(avatarSlot))
            if (quad is not TaurIK && quad.Enabled.Value)
                quad.Enabled.Value = false;

        var ik = avatarSlot.GetComponent<TaurIK>() ?? avatarSlot.AttachComponent<TaurIK>();
        if (!ik.Enabled.Value)
            ik.Enabled.Value = true;
        ik.Skeleton.Target = skeleton;
        ik.Rig.Target = rig;
        ik.UpperRig.Target = bipedRig;

        bool hasView = false;
        foreach (var point in OwnParts.Components<AvatarReferencePoint>(avatarSlot))
            hasView |= point.Kind.Value == AvatarReferenceKind.View;
        if (!hasView)
            AvatarCalibration.AutoPlaceTaurReferences(avatarSlot, rig, bipedRig);

        LumoraLogger.Debug($"TaurIK: attached ({rig.Bones.Count} body bones under '{bipedRig.TryGetBone(BodyNode.Head)?.SlotName.Value}'), other solvers off");
        return ik;
    }
}
