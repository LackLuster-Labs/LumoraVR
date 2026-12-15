// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Lumora.Core.Components.Interaction;
using Lumora.Core.Input;
using Lumora.Core.Math;

namespace Lumora.Core.Components.Avatar;

[ComponentCategory("Users/Avatar/Hands")]
public class HandPoseDriver : UserRootPart
{
    public readonly Sync<Chirality> Side = new();

    public readonly SyncRef<IHandPoseSourceComponent> PoseSource = null!;

    // wrist bone, resolved from the rig when unset
    public readonly SyncRef<Slot> HandRoot = null!;

    public readonly Sync<bool> PoseMetacarpals = new(true);

    // idle-to-fist blend the tool grip rides on, weight driven from here
    public readonly SyncRef<HandPoseBlend> GripBlend = null!;

    // saves need the rest pose even for bones missing from the bind table -xlinka
    protected readonly SyncRefList<Slot> _restBones = new();
    protected readonly SyncRefList<Slot> _restParents = new();
    protected readonly SyncFieldList<floatQ> _restRotations = new();

    private sealed class Segment
    {
        public Slot Bone = null!;
        public BodyNode Node;
        public FieldDrive<floatQ> Drive = null!;
        public floatQ RestLocalRotation;
        public floatQ Compensation = floatQ.Identity;
    }

    private sealed class Finger
    {
        public readonly Segment?[] Segments = new Segment?[4];

        public Segment? this[FingerSegmentType type]
            => (int)type < Segments.Length ? Segments[(int)type] : null;

        public Segment? Proximal => Segments[(int)FingerSegmentType.Proximal];

        public Segment? Farthest
        {
            get
            {
                for (int i = Segments.Length - 1; i >= 0; i--)
                    if (Segments[i] != null)
                        return Segments[i];
                return null;
            }
        }

        public bool IsValid => Proximal != null && !ReferenceEquals(Farthest, Proximal);
    }

    public enum PoseState
    {
        Unassigned,
        Rest,
        Idle,
        Grip,
        Tracked,
    }

    private readonly Finger[] _fingers = { new(), new(), new(), new(), new() };
    private HumanoidRig? _rig;
    private Slot? _handRoot;
    private bool _assigned;
    private Slot? _warnedHandRoot;
    private bool _handReset;
    private bool _rigMetacarpals = true;
    private double _nextBindCheck = double.NegativeInfinity;
    private double _nextAssignAttempt = double.NegativeInfinity;
    private double _assignedAt = double.NegativeInfinity;
    private int _rigsSearchedAt = -1;
    private HumanoidRig? _rigAround;
    private QuadrupedRig? _quadrupedAround;
    private float3 _handForward = float3.Forward;
    private float3 _handUp = float3.Up;
    private float3 _handRight = float3.Right;
    private float3 _middleKnuckle;
    private bool _waitingForBones;
    private double _nextWaitCheck = double.NegativeInfinity;
    private Slot? _warnedHeld;
    private HumanoidRig? _stoodDownFor;

    private HandTool? _handTool;
    private double _nextHandToolScan = double.NegativeInfinity;
    private readonly AvatarFaceWearer _wearer = new();
    private float _gripWeight;
    private FieldDrive<float>? _gripDrive;
    private const float GripBlendRate = 12f;

    public PoseState CurrentState { get; private set; }
    public float GripWeight => _gripWeight;
    public bool IsAssigned => _assigned;
    public bool RigMetacarpals => _rigMetacarpals;
    public float3 HandForward => _handForward;
    public float3 HandUp => _handUp;
    public float3 HandRight => _handRight;
    public Slot? CurrentHandRoot => _handRoot;

    // wrist to the middle finger's knuckle as the hand was bound, metres in hand space
    public bool TryGetKnuckle(out float3 knuckle)
    {
        knuckle = float3.Zero;
        if (!_assigned || _handRoot is not { IsDestroyed: false } root || _middleKnuckle.LengthSquared < 1e-12f)
            return false;
        knuckle = HandPoseHelper.FrameRotation(_handForward, _handUp).Inverse * _middleKnuckle * MathF.Abs(root.GlobalScale.x);
        return true;
    }

    public floatQ? CompensationOf(BodyNode node)
        => _fingers[(int)node.GetFingerType()][node.GetFingerSegmentType()]?.Compensation;

    public override void OnUpdate(float delta)
    {
        base.OnUpdate(delta);

        if (_assigned && BindingStale())
        {
            // a binding stale on creation, a bone already driven elsewhere so ours never takes, would be made and
            // dropped every frame, fifteen drives and a rest pose search per hand across a whole fucking crowd
            // wait a second before retrying, same as a failed bind -xlinka
            double now = World?.Time.TotalTime ?? 0.0;
            bool churned = now - _assignedAt < 1.0;
            ReleaseDrives();
            if (churned)
                _nextAssignAttempt = now + 1.0;
        }
        if (!_assigned && _waitingForBones)
        {
            // parked drives get granted by the link manager the frame their holder lets go, bind afresh then so the
            // rest pose is measured on a free hand. a changed rig drops the wait and binds as usual -xlinka
            if (AllGranted())
            {
                ReleaseDrives();
                TryAssign();
            }
            else if (WaitStale())
            {
                ReleaseDrives();
            }
        }
        else if (!_assigned)
        {
            if ((World?.Time.TotalTime ?? 0.0) >= _nextAssignAttempt)
                TryAssign();
        }
        if (!_assigned)
        {
            CurrentState = PoseState.Unassigned;
            return;
        }

        UpdateGripWeight(delta);
        if (!PoseWaits())
            DrivePose();
    }

    private Slot? _lodRoot;
    private ulong _lodRootAt = ulong.MaxValue;

    private bool PoseWaits()
    {
        ulong frame = World?.Time.UpdateIndex ?? 0;
        if (_lodRootAt == ulong.MaxValue || frame - _lodRootAt > 60 || frame < _lodRootAt)
        {
            _lodRoot = AvatarViewLod.RootOf(Slot);
            _lodRootAt = frame;
        }
        var view = AvatarViewLod.Look(_lodRoot);
        return view.Level != AvatarViewLod.Level.Full && !view.RunsThisFrame(frame);
    }

    public override void OnDestroy()
    {
        ReleaseDrives();
        _gripDrive?.Dispose();
        _gripDrive = null;
        base.OnDestroy();
    }

    // BINDING

    private void TryAssign()
    {
        int structure = Slot.StructureEpoch;
        if (structure != _rigsSearchedAt)
        {
            _rigAround = OwnParts.Above<HumanoidRig>(Slot) ?? OwnParts.Component<HumanoidRig>(Slot);
            _quadrupedAround = OwnParts.Above<QuadrupedRig>(Slot) ?? OwnParts.Component<QuadrupedRig>(Slot);
            _rigsSearchedAt = structure;
        }
        var rig = _rigAround;
        if (rig == null || rig.IsDestroyed)
            return;

        // quadruped keeps its HumanoidRig so this would fight the solver for paw digits
        // covers drivers already attached inside an imported avatar -xlinka
        var quadruped = _quadrupedAround;
        if (quadruped != null && !quadruped.IsDestroyed)
            return;

        var side = Side.Value;
        if (!rig.HasMinimalHand(side))
            return;

        var handRoot = HandRoot?.Target ?? rig.TryGetBone(side.HandNode());
        if (handRoot == null || handRoot.IsDestroyed)
            return;

        // an imported Animator holds the finger bones even paused, bloody thing, the avatars own machine switches it off once
        if (!ReferenceEquals(_stoodDownFor, rig) && OwnsAvatar())
        {
            _stoodDownFor = rig;
            Animator.StandDownOnRig(rig.Slot);
        }

        _rig = rig;
        _handRoot = handRoot;
        var skeletonRest = SkeletonRest(rig, side);
        foreach (var finger in HandPoseHelper.Fingers)
            AssignFinger(rig, finger, side, skeletonRest);

        if (HeldBone() is { } held)
        {
            // something else drives a finger, binding now would measure its pose as rest and get dropped the next
            // frame, once a second for as long as the avatar is worn. wait on the parked drives -xlinka
            if (!ReferenceEquals(_warnedHeld, held))
            {
                _warnedHeld = held;
                Logging.Logger.Warn($"HandPoseDriver: {side} hand on '{handRoot.SlotName.Value}' waits, '{held.SlotName.Value}' is driven by something else");
            }
            _waitingForBones = true;
            _nextWaitCheck = (World?.Time.TotalTime ?? 0.0) + 2.0;
            return;
        }

        if (!ComputeCoordinateCompensation())
        {
            ReleaseDrives();
            _nextAssignAttempt = (World?.Time.TotalTime ?? 0.0) + 1.0;
            return;
        }
        try
        {
            StoreRest();
        }
        catch (UnauthorizedAccessException)
        {
            // binding carries on while the rest fields are read-only -xlinka
        }
        _assigned = true;
        _assignedAt = World?.Time.TotalTime ?? 0.0;
        _handReset = false;
    }

    // the wearer, or the holder of an unworn avatar. nobody else switches anything under another user's root
    private bool OwnsAvatar()
    {
        if (World == null || Slot == null)
            return false;
        if (Slot.ActiveUserRoot != null)
            return Slot.IsUnderLocalUser;
        return Slot.HostSetsUp || Slot.IsMintedHere;
    }

    private Slot? HeldBone()
    {
        foreach (var finger in _fingers)
            foreach (var segment in finger.Segments)
                if (segment != null && !segment.Bone.IsDestroyed && !segment.Drive.IsLinkValid)
                    return segment.Bone;
        return null;
    }

    private bool AllGranted()
    {
        bool any = false;
        foreach (var finger in _fingers)
            foreach (var segment in finger.Segments)
            {
                if (segment == null)
                    continue;
                if (segment.Bone.IsDestroyed || !segment.Drive.IsLinkValid)
                    return false;
                any = true;
            }
        return any;
    }

    // checked every two seconds while waiting, for a re-keyed rig or a hand that went away
    private bool WaitStale()
    {
        double now = World?.Time.TotalTime ?? 0.0;
        if (now < _nextWaitCheck)
            return false;
        _nextWaitCheck = now + 2.0;
        if (_rig == null || _rig.IsDestroyed || _handRoot == null || _handRoot.IsDestroyed)
            return true;
        if (!ReferenceEquals(HandRoot?.Target ?? _rig.TryGetBone(Side.Value.HandNode()), _handRoot))
            return true;
        var side = Side.Value;
        foreach (var fingerType in HandPoseHelper.Fingers)
        {
            var finger = _fingers[(int)fingerType];
            for (var type = FingerSegmentType.Metacarpal; type <= FingerSegmentType.Distal; type++)
            {
                if (!fingerType.IsValidFinger(type))
                    continue;
                var bone = _rig.TryGetBone(fingerType.ComposeFinger(type, side));
                if (!ReferenceEquals(bone, finger[type]?.Bone) || bone is { IsDestroyed: true })
                    return true;
            }
        }
        return false;
    }

    private void AssignFinger(HumanoidRig rig, FingerType finger, Chirality side, Dictionary<Slot, floatQ>? skeletonRest)
    {
        var slots = _fingers[(int)finger].Segments;
        for (var type = FingerSegmentType.Metacarpal; type <= FingerSegmentType.Distal; type++)
        {
            slots[(int)type] = null;
            if (!finger.IsValidFinger(type))
                continue;
            var node = finger.ComposeFinger(type, side);
            var bone = rig.TryGetBone(node);
            if (bone == null || bone.IsDestroyed)
                continue;

            var rest = TryStoredRest(bone, out var stored) ? stored
                : skeletonRest != null && skeletonRest.TryGetValue(bone, out var bound)
                    ? bound : bone.LocalRotation.Value;
            var drive = FieldDrive<floatQ>.CreateLocal(this);
            drive.LocalValueOnly = true;
            drive.DriveTarget(bone.LocalRotation);
            // compensation is measured off the current hand pose, so set rest first
            drive.SetValue(rest);
            slots[(int)type] = new Segment
            {
                Bone = bone,
                Node = node,
                Drive = drive,
                RestLocalRotation = rest,
            };
        }
    }

    // skeletons rest not the bones, local drives still save and reach joiners so a worn save holds a pose
    // rest kept against a bone above the parent is another space, that bone keeps its current rotation -xlinka
    private static Dictionary<Slot, floatQ>? SkeletonRest(HumanoidRig rig, Chirality side)
    {
        var wanted = new HashSet<Slot>();
        foreach (var finger in HandPoseHelper.Fingers)
        {
            for (var type = FingerSegmentType.Metacarpal; type <= FingerSegmentType.Distal; type++)
            {
                if (!finger.IsValidFinger(type))
                    continue;
                var bone = rig.TryGetBone(finger.ComposeFinger(type, side));
                if (bone != null && !bone.IsDestroyed)
                    wanted.Add(bone);
            }
        }
        if (wanted.Count == 0 || rig.Slot == null)
            return null;

        Dictionary<Slot, floatQ>? rest = null;
        foreach (var skeleton in OwnParts.Components<SkeletonBuilder>(rig.Slot))
        {
            int count = System.Math.Min(skeleton.BoneSlots.Count, skeleton.RestPoseTransforms.Count);
            for (int i = 0; i < count; i++)
            {
                var bone = skeleton.BoneSlots[i];
                if (bone == null || !wanted.Contains(bone) || (rest != null && rest.ContainsKey(bone)))
                    continue;
                var transform = skeleton.RestPoseTransforms[i];
                if (!transform.IsFinite)
                    continue;
                transform.Decompose(out var position, out var rotation, out _);
                var local = bone.LocalPosition.Value;
                if ((position - local).LengthSquared > local.LengthSquared * 1e-4f + 1e-12f)
                    continue;
                rest ??= new Dictionary<Slot, floatQ>();
                rest[bone] = rotation.Normalized;
            }
        }
        return rest;
    }

    private bool TryStoredRest(Slot bone, out floatQ rotation)
    {
        int count = System.Math.Min(_restBones.Count, System.Math.Min(_restParents.Count, _restRotations.Count));
        for (int i = 0; i < count; i++)
        {
            if (_restBones[i] == bone && _restParents[i] == bone.Parent)
            {
                rotation = _restRotations[i];
                float length = floatQ.Dot(rotation, rotation);
                return float.IsFinite(length) && length > 0.5f;
            }
        }
        rotation = floatQ.Identity;
        return false;
    }

    private void StoreRest()
    {
        // the host skips another user's body too, an add there gets refused and throws on every join -xlinka
        if (World == null || Slot.ActiveUserRoot != null && !Slot.IsUnderLocalUser
            || !(Slot.HostSetsUp || Slot.IsUnderLocalUser || Slot.IsMintedHere))
            return;
        // these lists can arrive in separate sync batches -xlinka
        if (_restBones.Count != _restParents.Count || _restBones.Count != _restRotations.Count)
            return;
        foreach (var finger in _fingers)
            foreach (var segment in finger.Segments)
            {
                if (segment == null || TryStoredRest(segment.Bone, out _))
                    continue;
                int index = -1;
                for (int i = 0; i < _restBones.Count; i++)
                    if (_restBones[i] == segment.Bone)
                    {
                        index = i;
                        break;
                    }
                if (index >= 0 && index < _restParents.Count && index < _restRotations.Count)
                {
                    _restParents[index] = segment.Bone.Parent;
                    _restRotations[index] = segment.RestLocalRotation;
                }
                else
                {
                    _restBones.Add(segment.Bone);
                    _restParents.Add(segment.Bone.Parent);
                    _restRotations.Add(segment.RestLocalRotation);
                }
            }
    }

    private bool BindingStale()
    {
        if (_rig == null || _rig.IsDestroyed || _handRoot == null || _handRoot.IsDestroyed)
            return true;
        var wanted = HandRoot?.Target ?? _rig.TryGetBone(Side.Value.HandNode());
        if (!ReferenceEquals(wanted, _handRoot))
            return true;

        foreach (var finger in _fingers)
            foreach (var segment in finger.Segments)
                if (segment != null && (segment.Bone.IsDestroyed || !segment.Drive.IsLinkValid))
                    return true;

        double now = World?.Time.TotalTime ?? 0.0;
        if (now < _nextBindCheck)
            return false;
        _nextBindCheck = now + 1.0;
        if (_meshesDue.Count > 0 && MeshesArrived())
            return true;

        var side = Side.Value;
        foreach (var fingerType in HandPoseHelper.Fingers)
        {
            var finger = _fingers[(int)fingerType];
            for (var type = FingerSegmentType.Metacarpal; type <= FingerSegmentType.Distal; type++)
            {
                if (!fingerType.IsValidFinger(type))
                    continue;
                var bone = _rig.TryGetBone(fingerType.ComposeFinger(type, side));
                if (!ReferenceEquals(bone, finger[type]?.Bone))
                    return true;
                // rest data can arrive after the bone map -xlinka
                if (bone != null && finger[type] is { } segment && TryStoredRest(bone, out var stored)
                    && 1f - MathF.Abs(floatQ.Dot(stored, segment.RestLocalRotation)) > 1e-5f)
                    return true;
            }
        }
        return false;
    }

    // restore authored rotation so a rebind measures the rig at rest
    private void ReleaseDrives()
    {
        foreach (var finger in _fingers)
        {
            for (int i = 0; i < finger.Segments.Length; i++)
            {
                var segment = finger.Segments[i];
                if (segment == null)
                    continue;
                if (segment.Drive.IsLinkValid && !segment.Bone.IsDestroyed)
                    segment.Drive.SetValue(segment.RestLocalRotation);
                segment.Drive.Dispose();
                finger.Segments[i] = null;
            }
        }
        _rig = null;
        _handRoot = null;
        _assigned = false;
        _handReset = false;
        _waitingForBones = false;
    }

    // COMPENSATION

    private Finger? LeftMostFinger => Side.Value == Chirality.Right ? FirstValid(FingerType.Index, FingerType.Pinky) : FirstValid(FingerType.Pinky, FingerType.Index);

    private Finger? RightMostFinger => Side.Value == Chirality.Right ? FirstValid(FingerType.Pinky, FingerType.Index) : FirstValid(FingerType.Index, FingerType.Pinky);

    private Finger? FirstValid(FingerType from, FingerType to)
    {
        int step = to >= from ? 1 : -1;
        for (int f = (int)from; ; f += step)
        {
            if (_fingers[f].IsValid)
                return _fingers[f];
            if (f == (int)to)
                return null;
        }
    }

    private bool ComputeCoordinateCompensation()
    {
        var handRoot = _handRoot;
        if (handRoot == null)
            return false;
        var leftMost = LeftMostFinger;
        var rightMost = RightMostFinger;
        if (leftMost == null || rightMost == null || ReferenceEquals(leftMost, rightMost))
        {
            // warn once per hand not per retry, retries run every second while worn and a warning a second per hand
            // turns a session log into 292 MB of fucking stack traces
            // still retried silently in case the rig grows fingers -xlinka
            if (!ReferenceEquals(_warnedHandRoot, handRoot))
            {
                _warnedHandRoot = handRoot;
                Logging.Logger.Warn($"HandPoseDriver: {Side.Value} hand on '{handRoot.SlotName.Value}' has fewer than two fingers with two segments; not posing it");
            }
            return false;
        }

        float3 Knuckle(Finger finger) => handRoot.GlobalVectorToLocal(finger.Proximal!.Bone.GlobalPosition - handRoot.GlobalPosition);
        float3 forward = float3.Zero;
        for (var type = FingerType.Index; type <= FingerType.Pinky; type++)
        {
            var finger = _fingers[(int)type];
            if (finger.IsValid)
                forward += Knuckle(finger);
        }
        forward = forward.Normalized;
        float3 across = Knuckle(rightMost) - Knuckle(leftMost);
        _handUp = float3.Cross(across, forward).Normalized;
        if (forward.LengthSquared < 0.5f || _handUp.LengthSquared < 0.5f)
            return false;

        // An offset wrist would turn every finger sideways. The middle finger is straight in the open pose.
        var middle = _fingers[(int)FingerType.Middle];
        _middleKnuckle = Knuckle(middle.IsValid ? middle : leftMost);
        if (middle.Proximal is { } start && middle.Farthest is { } end && end.Bone.IsDescendantOf(start.Bone))
        {
            var axis = handRoot.GlobalVectorToLocal(end.Bone.GlobalPosition - start.Bone.GlobalPosition);
            var flat = (axis - _handUp * float3.Dot(axis, _handUp)).Normalized;
            if (float3.Dot(flat, forward) > 0.7f)
                forward = flat;
        }
        _handForward = forward;
        _handRight = float3.Cross(forward, _handUp).Normalized;

        bool isLeft = Side.Value == Chirality.Left;
        var skinned = SkinnedBones(_rig);
        var flesh = Fingertips();
        foreach (var fingerType in HandPoseHelper.Fingers)
        {
            var up = fingerType == FingerType.Thumb ? (isLeft ? _handRight : -_handRight) : _handUp;
            ComputeCoordinateCompensation(_fingers[(int)fingerType], handRoot, up, skinned, flesh);
        }

        // under a proximal segment's length from the wrist = stub, posing stubs fans the palm
        int count = 0;
        float distance = 0f;
        for (var type = FingerType.Index; type <= FingerType.Pinky; type++)
        {
            var metacarpal = _fingers[(int)type][FingerSegmentType.Metacarpal];
            if (metacarpal == null)
                continue;
            distance += float3.Distance(handRoot.GlobalPosition, metacarpal.Bone.GlobalPosition);
            count++;
        }
        _rigMetacarpals = true;
        if (count > 0)
        {
            distance /= count;
            var reference = isLeft ? rightMost : leftMost;
            Slot? first = null;
            Slot? second = null;
            for (var type = FingerSegmentType.Proximal; type <= FingerSegmentType.Distal; type++)
            {
                var segment = reference[type];
                if (segment == null)
                    continue;
                if (first != null)
                {
                    second = segment.Bone;
                    break;
                }
                first = segment.Bone;
            }
            if (first != null && second != null)
                _rigMetacarpals = distance >= float3.Distance(first.GlobalPosition, second.GlobalPosition);
        }

        Logging.Logger.Debug($"HandPoseDriver: {Side.Value} bound on '{handRoot.SlotName.Value}' forward={_handForward} up={_handUp} right={_handRight} metacarpals={_rigMetacarpals}");
        return true;
    }

    // meshes still loading when the hand was bound, it gets bound again once one arrives
    private readonly List<SkinnedMeshRenderer> _meshesDue = new();

    private Dictionary<Slot, float3>? Fingertips()
    {
        _meshesDue.Clear();
        if (_rig?.Slot == null)
            return null;
        var ends = new HashSet<Slot>();
        foreach (var finger in _fingers)
        {
            if (finger.Farthest is { } end && !ReferenceEquals(end, finger.Proximal))
                ends.Add(end.Bone);
        }
        return ends.Count == 0 ? null : FingerFlesh.Find(_rig.Slot, ends, _meshesDue);
    }

    private bool MeshesArrived()
    {
        bool arrived = false;
        for (int i = _meshesDue.Count - 1; i >= 0; i--)
        {
            var renderer = _meshesDue[i];
            bool here = !renderer.IsDestroyed && renderer.MeshAsset.Asset?.MeshData != null;
            arrived |= here;
            if (here || renderer.IsDestroyed)
                _meshesDue.RemoveAt(i);
        }
        return arrived;
    }

    // the last finger segment has no joint after it, so its direction comes from the skin it moves. going by the bones
    // kept a fingertip modelled a little aside bent in every bloody pose
    // only sideways, a nail or pad shifts the centre up or down without any bend. a tip curled far off its finger is a
    // pose an old save stored as rest, then the skin decides everything - xlinka
    private static float3 AimAtFlesh(float3 axis, float3 up, float3 line)
    {
        var lateral = float3.Cross(up, axis).Normalized;
        float aside = float3.Dot(line, lateral);
        var inPlane = line - lateral * aside;
        if (lateral.LengthSquared < 0.5f || inPlane.LengthSquared < aside * aside * 0.3f)
            return axis;
        float straight = inPlane.Length;
        return float3.Dot(inPlane, axis) < straight * 0.8f ? line.Normalized : (axis * straight + lateral * aside).Normalized;
    }

    private void ComputeCoordinateCompensation(Finger finger, Slot handRoot, float3 up, HashSet<Slot> skinned, Dictionary<Slot, float3>? flesh)
    {
        Slot previous = handRoot;
        float3 forward = _handForward;
        bool first = true;
        foreach (var segment in finger.Segments)
        {
            if (segment == null)
                continue;
            var bone = segment.Bone;
            var pivot = bone.GlobalPosition;
            var incoming = handRoot.GlobalVectorToLocal(pivot - previous.GlobalPosition);
            var next = NextKeyed(segment, out bool tip);
            if (next == null)
            {
                next = NextChainSegment(bone, skinned);
                tip = true;
            }
            var axis = incoming.Normalized;
            while (next != null)
            {
                var offset = handRoot.GlobalVectorToLocal(next.GlobalPosition - pivot);
                if (offset.LengthSquared > incoming.LengthSquared * 1e-6f && (!tip || next.GetComponent<CapsuleCollider>() == null))
                {
                    axis = offset.Normalized;
                    break;
                }
                next = NextChainSegment(next, skinned);
                tip = true;
            }

            if (tip && !first)
            {
                // A nail or claw can sit to one side of the distal joint. Keep its curl in the finger's plane.
                var lateral = float3.Cross(up, forward).Normalized;
                axis = float3.Dot(axis, forward) < 0.5f ? forward
                    : (axis - lateral * float3.Dot(axis, lateral)).Normalized;
            }
            if (axis.LengthSquared < 0.5f)
                axis = forward;
            if (!first && ReferenceEquals(segment, finger.Farthest) && flesh != null && flesh.TryGetValue(bone, out var skin))
            {
                var line = handRoot.GlobalVectorToLocal(bone.LocalPointToGlobal(skin) - pivot);
                if (line.LengthSquared > incoming.LengthSquared * 0.01f)
                    axis = AimAtFlesh(axis, HandPoseHelper.FromToRotation(forward, axis) * up, line);
            }

            // Carry the knuckle's bend axis down the chain just as RotationsFromPositions does.
            if (!first)
                up = HandPoseHelper.FromToRotation(forward, axis) * up;
            var frame = HandPoseHelper.FrameRotation(axis, up);
            segment.Compensation = (frame.Inverse * handRoot.GlobalRotationToLocal(bone.GlobalRotation)).Normalized;
            up = frame * float3.Up;
            forward = axis;
            previous = bone;
            first = false;
        }
    }

    // child search below gives up on a bone with a second child like garments or helpers, then aims from the joint above -xlinka
    private Slot? NextKeyed(Segment segment, out bool isTip)
    {
        isTip = false;
        var rig = _rig;
        if (rig == null)
            return null;
        var finger = segment.Node.GetFingerType();
        var side = segment.Node.GetChirality();
        for (var type = segment.Node.GetFingerSegmentType() + 1; type <= FingerSegmentType.Tip; type++)
        {
            if (!finger.IsValidFinger(type))
                continue;
            var next = rig.TryGetBone(finger.ComposeFinger(type, side));
            if (next == null || next.IsDestroyed)
                continue;
            if (!next.IsDescendantOf(segment.Bone))
                return null;
            isTip = type == FingerSegmentType.Tip;
            return next;
        }
        return null;
    }

    // only a bone a mesh skins or a bare end bone carries the finger on. a touch point, nail, claw or ring hung under a
    // finger sits off its line, and a segment aimed at one gets posed bent sideways by that much -xlinka
    private static Slot? NextChainSegment(Slot root, HashSet<Slot> skinned)
    {
        Slot? candidate = null;
        int candidates = 0;
        foreach (var child in root.Children)
        {
            if (!CarriesFinger(child, skinned))
                continue;
            candidate = child;
            candidates++;
        }
        return candidates == 1 ? candidate : null;
    }

    private static bool CarriesFinger(Slot child, HashSet<Slot> skinned)
    {
        if (skinned.Contains(child))
            return true;
        if (child.Components.Count != 0)
            return false;
        string name = child.SlotName.Value?.ToLowerInvariant() ?? string.Empty;
        return name.Contains("end") || name.Contains("tip");
    }

    // every bone some mesh skins under the rig -xlinka
    private static HashSet<Slot> SkinnedBones(HumanoidRig? rig)
    {
        var bones = new HashSet<Slot>();
        if (rig?.Slot == null)
            return bones;
        foreach (var skeleton in OwnParts.Components<SkeletonBuilder>(rig.Slot))
        {
            for (int i = 0; i < skeleton.BoneSlots.Count; i++)
            {
                if (skeleton.BoneSlots[i] is { IsDestroyed: false } bone)
                    bones.Add(bone);
            }
        }
        return bones;
    }

    // DRIVING

    private void DrivePose()
    {
        var handRoot = _handRoot;
        var source = PoseSource?.Target;
        var side = Side.Value;
        // a held item can pose some fingers itself, the rest stay with the source
        bool held = GrabPoseHand.Of(_wearer.Current, side)?.MixFingers(source, _held) == true;
        if (handRoot == null || !held && (source == null || !source.IsHandTracked(side)))
        {
            CurrentState = PoseState.Rest;
            if (_handReset)
                return;
            ResetToRest();
            _handReset = true;
            return;
        }

        _handReset = false;
        CurrentState = source != null ? StateOf(source, side) : PoseState.Rest;
        floatQ handSpace = HandPoseHelper.FrameRotation(_handForward, _handUp);
        bool metacarpals = PoseMetacarpals.Value && _rigMetacarpals && source?.TracksMetacarpals == true;

        foreach (var fingerType in HandPoseHelper.Fingers)
        {
            var finger = _fingers[(int)fingerType];
            for (var type = FingerSegmentType.Metacarpal; type <= FingerSegmentType.Distal; type++)
            {
                var segment = finger[type];
                if (segment == null || !segment.Drive.IsLinkValid)
                    continue;

                if (type == FingerSegmentType.Metacarpal && fingerType != FingerType.Thumb && !metacarpals)
                {
                    segment.Drive.SetValue(segment.RestLocalRotation);
                    continue;
                }
                floatQ rotation;
                if (held)
                    rotation = _held[segment.Node.GetFingerSegmentIndex()];
                else if (!source!.TryGetFingerRotation(segment.Node, out rotation))
                {
                    segment.Drive.SetValue(segment.RestLocalRotation);
                    continue;
                }

                var parent = segment.Bone.Parent ?? handRoot;
                floatQ inParent = parent.SpaceRotationToLocal(handSpace * rotation, handRoot);
                segment.Drive.SetValue((inParent * segment.Compensation).Normalized);
            }
        }
    }

    private readonly floatQ[] _held = HandPoseHelper.NewRotations();

    private void ResetToRest()
    {
        foreach (var finger in _fingers)
            foreach (var segment in finger.Segments)
                if (segment != null && segment.Drive.IsLinkValid)
                    segment.Drive.SetValue(segment.RestLocalRotation);
    }

    private PoseState StateOf(IHandPoseSource source, Chirality side)
    {
        var active = source is HandPoseMultiplexer multiplexer ? multiplexer.ActiveSource(side) : source;
        var grip = GripBlend?.Target;
        if (grip != null && ReferenceEquals(active, grip))
            return _gripWeight > 0f ? PoseState.Grip : PoseState.Idle;
        return PoseState.Tracked;
    }

    // TOOL GRIP

    // ActiveToolItem replicates, so every peer eases the same weight and the blend write stays local
    private void UpdateGripWeight(float delta)
    {
        bool wanted = false;
        var tool = ResolveHandTool();
        if (tool != null)
            wanted = tool.ActiveToolItem.Target != null;

        float target = wanted ? 1f : 0f;
        float t = System.Math.Clamp(1f - MathF.Exp(-GripBlendRate * MathF.Max(delta, 0f)), 0f, 1f);
        _gripWeight += (target - _gripWeight) * t;
        if (_gripWeight < 0.001f)
            _gripWeight = 0f;
        else if (_gripWeight > 0.999f)
            _gripWeight = 1f;

        var blend = GripBlend?.Target;
        if (blend == null || blend.IsDestroyed)
        {
            if (_gripDrive != null)
            {
                _gripDrive.Dispose();
                _gripDrive = null;
            }
            return;
        }
        if (_gripDrive == null || !ReferenceEquals(_gripDrive.Field, blend.Weight))
        {
            _gripDrive?.Dispose();
            _gripDrive = FieldDrive<float>.CreateLocal(this);
            _gripDrive.LocalValueOnly = true;
            _gripDrive.DriveTarget(blend.Weight);
        }
        _gripDrive.SetValue(_gripWeight);
    }

    private HandTool? ResolveHandTool()
    {
        if (_wearer.Update(Slot))
        {
            _handTool = null;
            _nextHandToolScan = double.NegativeInfinity;
        }
        var rootSlot = _wearer.Current?.Slot;
        if (rootSlot == null || rootSlot.IsDestroyed)
            return null;

        if (_handTool != null && !_handTool.IsDestroyed && _handTool.Side.Value == Side.Value)
            return _handTool;

        double now = World?.Time.TotalTime ?? 0.0;
        if (now < _nextHandToolScan)
            return null;
        _nextHandToolScan = now + 1.0;

        var side = Side.Value;
        _handTool = OwnParts.Component<HandTool>(rootSlot, t => t.Side.Value == side);
        return _handTool;
    }
}
