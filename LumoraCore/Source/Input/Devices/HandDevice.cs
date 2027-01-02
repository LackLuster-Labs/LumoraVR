// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections;
using System.Collections.Generic;
using Lumora.Core.Math;

namespace Lumora.Core.Input;

public enum HandFeed
{
    None,
    RuntimeSkeleton,
    Synthesized,
}

// 26 tracking-space joints in the right-handed XR_EXT_hand_tracking frame
// +Y points out of the hand back and -Z toward the next joint; convert other rotation conventions before use - xlinka
public struct HandJointSample
{
    public float3 Position;
    public floatQ Rotation;
    public float Radius;
    public bool PositionValid;
    public bool OrientationValid;
    public bool PositionTracked;
    public bool OrientationTracked;
}

// XRHandTracker uses +Y along the bone and -Z out of the hand back
// remove its fixed half turn from every rotation, including palm and wrist, to recover OpenXR axes
// leave positions and radii unchanged - xlinka
public static class HandJointConventions
{
    // godots turn, applied after the joints own rotation, OpenXR +Z to -Y, +Y to -Z
    public static readonly floatQ GodotHumanoidAdjustment = new floatQ(0f, -0.70710678f, 0.70710678f, 0f);
    private static readonly floatQ GodotHumanoidAdjustmentInverse = GodotHumanoidAdjustment.Inverse;

    public static floatQ FromGodotHumanoidFrame(floatQ godotJointRotation)
        => (godotJointRotation * GodotHumanoidAdjustmentInverse).Normalized;
}

public enum HandJoint
{
    Palm = 0,
    Wrist = 1,
    ThumbMetacarpal = 2,
    ThumbProximal = 3,
    ThumbDistal = 4,
    ThumbTip = 5,
    IndexMetacarpal = 6,
    IndexProximal = 7,
    IndexIntermediate = 8,
    IndexDistal = 9,
    IndexTip = 10,
    MiddleMetacarpal = 11,
    MiddleProximal = 12,
    MiddleIntermediate = 13,
    MiddleDistal = 14,
    MiddleTip = 15,
    RingMetacarpal = 16,
    RingProximal = 17,
    RingIntermediate = 18,
    RingDistal = 19,
    RingTip = 20,
    PinkyMetacarpal = 21,
    PinkyProximal = 22,
    PinkyIntermediate = 23,
    PinkyDistal = 24,
    PinkyTip = 25,
    Count = 26,
}

// Tracked uses tracking space; LocalPosition and LocalRotation are relative to the hand root - xlinka
public sealed class HandSegment
{
    public readonly HandFinger Finger;
    public readonly FingerSegmentType SegmentType;
    public readonly BodyNode Node;
    public readonly int Index;
    public readonly TrackedObject Tracked;

    public float3 LocalPosition;
    public floatQ LocalRotation = floatQ.Identity;
    public float Radius = HandPoseSynth.DefaultJointRadius;

    // same segment in the poser's hand space, see HandDevice.HandFrameRotation
    public float3 HandSpacePosition;
    public floatQ HandSpaceRotation = floatQ.Identity;

    public bool IsTracking => Tracked.IsTracking;

    internal HandSegment(HandFinger finger, FingerSegmentType segmentType, TrackedObject tracked)
    {
        Finger = finger;
        SegmentType = segmentType;
        Node = finger.Type.ComposeFinger(segmentType, finger.Hand.Side);
        Index = Node.GetFingerSegmentIndex();
        Tracked = tracked;
    }

    public HandSegment? PreviousSegment => SegmentType switch
    {
        FingerSegmentType.Proximal => Finger.Metacarpal,
        FingerSegmentType.Intermediate => Finger.Proximal,
        FingerSegmentType.Distal => Finger.Type == FingerType.Thumb ? Finger.Proximal : Finger.Intermediate,
        FingerSegmentType.Tip => Finger.Distal,
        _ => null,
    };

    public HandSegment? NextSegment => SegmentType switch
    {
        FingerSegmentType.Metacarpal => Finger.Proximal,
        FingerSegmentType.Proximal => Finger.Type == FingerType.Thumb ? Finger.Distal : Finger.Intermediate,
        FingerSegmentType.Intermediate => Finger.Distal,
        FingerSegmentType.Distal => Finger.Tip,
        _ => null,
    };
}

public sealed class HandFinger : IEnumerable<HandSegment>
{
    public readonly HandDevice Hand;
    public readonly FingerType Type;
    public readonly HandSegment Metacarpal;
    public readonly HandSegment Proximal;
    public readonly HandSegment? Intermediate;
    public readonly HandSegment Distal;
    public readonly HandSegment Tip;

    internal HandFinger(HandDevice hand, FingerType type, Func<BodyNode, TrackedObject> acquire)
    {
        Hand = hand;
        Type = type;
        Metacarpal = Make(FingerSegmentType.Metacarpal, acquire);
        Proximal = Make(FingerSegmentType.Proximal, acquire);
        if (type != FingerType.Thumb)
            Intermediate = Make(FingerSegmentType.Intermediate, acquire);
        Distal = Make(FingerSegmentType.Distal, acquire);
        Tip = Make(FingerSegmentType.Tip, acquire);
    }

    private HandSegment Make(FingerSegmentType seg, Func<BodyNode, TrackedObject> acquire)
        => new HandSegment(this, seg, acquire(Type.ComposeFinger(seg, Hand.Side)));

    public HandSegment this[FingerSegmentType segment] => segment switch
    {
        FingerSegmentType.Metacarpal => Metacarpal,
        FingerSegmentType.Proximal => Proximal,
        FingerSegmentType.Intermediate => Intermediate ?? throw new ArgumentException("The thumb has no intermediate segment"),
        FingerSegmentType.Distal => Distal,
        FingerSegmentType.Tip => Tip,
        _ => throw new ArgumentException($"Invalid segment: {segment}"),
    };

    public IEnumerator<HandSegment> GetEnumerator()
    {
        yield return Metacarpal;
        yield return Proximal;
        if (Intermediate != null)
            yield return Intermediate;
        yield return Distal;
        yield return Tip;
    }

    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
}

// TrackedObject stays in tracking space. root-relative poses = -Z forward, +Y up, +X right, right-handed
// segment frame = -Z along the bone toward the next segment, +Y out of the back of the hand
// poser hand space IHandPoseSource = wrist origin, +Z along extended fingers, +Y out of the back of the hand
// thats the wrist frame turned half a turn about its own Y, for positions and segment frames alike -xlinka
public sealed class HandDevice : InputDevice, IEnumerable<HandFinger>
{
    public const int SegmentTrackedPriority = 120;

    public readonly Chirality Side;
    public readonly HandFinger Thumb;
    public readonly HandFinger Index;
    public readonly HandFinger Middle;
    public readonly HandFinger Ring;
    public readonly HandFinger Pinky;

    public readonly TrackedObject Palm;
    public readonly TrackedObject Wrist;

    public bool IsTracking { get; private set; }
    public bool TracksMetacarpals { get; set; }
    public float Confidence { get; private set; }
    public float GrabStrength { get; private set; }
    public float PinchStrength { get; private set; }
    public HandFeed Feed { get; private set; }

    // tracking-space pose every root-relative pose is relative to
    public float3 RootPosition { get; private set; }
    public floatQ RootRotation { get; private set; } = floatQ.Identity;

    public float3 PalmLocalPosition { get; private set; }
    public floatQ PalmLocalRotation { get; private set; } = floatQ.Identity;
    public float3 WristLocalPosition { get; private set; }
    public floatQ WristLocalRotation { get; private set; } = floatQ.Identity;

    // avatar sockets, -Z toward the fingers, +Y toward the thumb. runtime wrist joints, +Y out of the back of the
    // hand
    // keep that conversion separate from laser aim
    public bool TryGetSocketPose(out float3 position, out floatQ rotation)
    {
        float3 wristPosition = WristLocalPosition;
        floatQ wristRotation = WristLocalRotation;
        if (_heldBlend > 0f)
        {
            wristPosition = float3.Lerp(wristPosition, _heldWristPosition, _heldBlend);
            wristRotation = floatQ.Slerp(wristRotation, _heldWristRotation, _heldBlend);
        }
        position = RootPosition + RootRotation * wristPosition;
        rotation = (RootRotation * wristRotation * HandPoseSynth.WristRotation(Side).Inverse).Normalized;
        return IsTracking && float.IsFinite(position.x) && float.IsFinite(position.y) && float.IsFinite(position.z)
            && float.IsFinite(rotation.x) && float.IsFinite(rotation.y) && float.IsFinite(rotation.z) && float.IsFinite(rotation.w);
    }

    // poser hand frame, root relative = wrist origin, +Z along the fingers, +Y out of the back
    public float3 HandFrameOrigin => WristLocalPosition;
    public floatQ HandFrameRotation { get; private set; } = floatQ.Identity;
    public float3 PalmHandSpacePosition { get; private set; }
    public floatQ PalmHandSpaceRotation { get; private set; } = floatQ.Identity;

    private static readonly floatQ HalfTurnAboutY = floatQ.AxisAngle(float3.Up, MathF.PI);

    // THE WRIST WHILE A CONTROLLER IS IN THE HAND
    // controller skeletons move the wrist 2-10 degrees, up to 1 cm, off the buttons so each click moves the socket
    // while held socket uses the wrists settled spot on the controller, settled only while nothing is pressed -xlinka
    private const float HeldWristSettleSeconds = 2f;
    private const float HeldBlendRate = 8f;
    private float3 _heldWristPosition;
    private floatQ _heldWristRotation = floatQ.Identity;
    private bool _heldWristKnown;
    private float _heldBlend;

    public bool ControllerInHand { get; private set; }

    // the runtime skeleton came from the headset cameras, not a controller. the only signal that
    // tells free-hand tracking from a controller-emitted skeleton: ControllerInHand stays true on
    // camera skeletons too (stand-in controller at the palm passes its distance check) -lillypk
    public bool CameraHand { get; private set; }

    private readonly HandSegment[] _segments = new HandSegment[HandPoseSynth.SegmentCount];
    private readonly float3[] _scratchPositions = new float3[HandPoseSynth.SegmentCount];
    private readonly floatQ[] _scratchRotations = new floatQ[HandPoseSynth.SegmentCount];
    private readonly float[] _curl = new float[HandPoseSynth.FingerCount];
    private readonly float[] _splay = new float[HandPoseSynth.FingerCount];
    private TrackingSpace? _space;

    public const float SynthesizedConfidence = 0.2f;

    // reference ratios from the pose model itself so a synthesized fist reads exactly 1 and an open hand exactly 0
    // per side, built once -xlinka
    private static readonly StrengthReference?[] References = new StrengthReference?[3];

    private sealed class StrengthReference
    {
        public readonly float[] OpenReach = new float[HandPoseSynth.FingerCount];
        public readonly float[] ClosedReach = new float[HandPoseSynth.FingerCount];
        public float OpenPinch;
        public float KnuckleSpan;
    }

    public HandDevice(InputInterface input, Chirality side, TrackedObject? wrist = null, int priority = SegmentTrackedPriority)
    {
        if (side == Chirality.None)
            throw new ArgumentException("A hand needs a side");
        Side = side;

        input.RegisterInputDevice(this, side + " Hand");

        Palm = input.CreateDevice<TrackedObject>("VR_" + side.PalmNode());
        Palm.CorrespondingBodyNode = side.PalmNode();
        Palm.Priority = priority;

        if (wrist == null)
        {
            wrist = input.CreateDevice<TrackedObject>("VR_" + side.HandNode());
            wrist.CorrespondingBodyNode = side.HandNode();
            wrist.Priority = priority;
        }
        Wrist = wrist;

        TrackedObject Acquire(BodyNode node)
        {
            var tracked = input.CreateDevice<TrackedObject>("VR_" + node);
            tracked.CorrespondingBodyNode = node;
            tracked.Priority = priority;
            return tracked;
        }

        Thumb = new HandFinger(this, FingerType.Thumb, Acquire);
        Index = new HandFinger(this, FingerType.Index, Acquire);
        Middle = new HandFinger(this, FingerType.Middle, Acquire);
        Ring = new HandFinger(this, FingerType.Ring, Acquire);
        Pinky = new HandFinger(this, FingerType.Pinky, Acquire);

        foreach (var finger in this)
            foreach (var segment in finger)
                _segments[segment.Index] = segment;

        TracksMetacarpals = true;
        SetTracking(false, force: true);
    }

    public HandFinger this[FingerType type] => type switch
    {
        FingerType.Thumb => Thumb,
        FingerType.Index => Index,
        FingerType.Middle => Middle,
        FingerType.Ring => Ring,
        FingerType.Pinky => Pinky,
        _ => throw new ArgumentException($"Invalid finger: {type}"),
    };

    public HandSegment this[BodyNode node]
    {
        get
        {
            if (node.GetChirality() != Side)
                throw new ArgumentException($"{node} is not on the {Side} hand");
            int index = node.GetFingerSegmentIndex();
            if (index < 0)
                throw new ArgumentException($"{node} is not a finger segment");
            return _segments[index];
        }
    }

    public bool TryGetSegment(BodyNode node, out HandSegment segment)
    {
        int index = node.GetFingerSegmentIndex();
        if (index < 0 || node.GetChirality() != Side)
        {
            segment = null!;
            return false;
        }
        segment = _segments[index];
        return true;
    }

    public IEnumerator<HandFinger> GetEnumerator()
    {
        yield return Thumb;
        yield return Index;
        yield return Middle;
        yield return Ring;
        yield return Pinky;
    }

    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

    public void SetTrackingSpace(TrackingSpace? space)
    {
        _space = space;
        Palm.TrackingSpace = space!;
        for (int i = 0; i < _segments.Length; i++)
            _segments[i].Tracked.TrackingSpace = space!;
    }

    // whole hand, palm and every segment follow. the wrist object belongs to the controller path and keeps its own flag
    public void SetTracking(bool tracking, bool force = false)
    {
        if (IsTracking == tracking && !force)
            return;
        IsTracking = tracking;
        Palm.IsTracking = tracking;
        Palm.IsDeviceActive = tracking;
        for (int i = 0; i < _segments.Length; i++)
        {
            var tracked = _segments[i].Tracked;
            tracked.IsTracking = tracking;
            tracked.IsDeviceActive = tracking;
        }
        if (!tracking)
        {
            Feed = HandFeed.None;
            CameraHand = false;
            Confidence = 0f;
            GrabStrength = 0f;
            PinchStrength = 0f;
            PinchGrab = false;
            Array.Clear(_haveGood);
        }
    }

    public void SetDeviceActive(bool active)
    {
        IsDeviceActive = active;
        Palm.IsDeviceActive = active && Palm.IsTracking;
        for (int i = 0; i < _segments.Length; i++)
            _segments[i].Tracked.IsDeviceActive = active && _segments[i].Tracked.IsTracking;
    }

    public void SetRoot(float3 position, floatQ rotation)
    {
        RootPosition = position;
        RootRotation = rotation;
    }

    // takes a hand-root relative pose, the tracked object gets it composed into tracking space
    public void SetSegment(int index, float3 localPosition, floatQ localRotation, float radius = HandPoseSynth.DefaultJointRadius)
    {
        var segment = _segments[index];
        segment.LocalPosition = localPosition;
        segment.LocalRotation = localRotation;
        segment.Radius = radius;
        Compose(segment.Tracked, localPosition, localRotation);
    }

    public void SetPalm(float3 localPosition, floatQ localRotation)
    {
        PalmLocalPosition = localPosition;
        PalmLocalRotation = localRotation;
        Compose(Palm, localPosition, localRotation);
    }

    public void SetWrist(float3 localPosition, floatQ localRotation)
    {
        WristLocalPosition = localPosition;
        WristLocalRotation = localRotation;
    }

    private void Compose(TrackedObject tracked, float3 localPosition, floatQ localRotation)
    {
        tracked.RawPosition = RootPosition + RootRotation * localPosition;
        tracked.RawRotation = RootRotation * localRotation;
        tracked.TrackingSpace = _space!;
    }

    // 24 finger joints land on segments in body node order, the same order in both skeletons
    // cameraHand = optical hand tracking, a controller next to it can take the wrist but never the fingers
    public void ApplySkeleton(ReadOnlySpan<HandJointSample> joints, float3 rootPosition, floatQ rootRotation,
        bool controllerInHand = false, bool settleWrist = false, float deltaTime = 0f, bool cameraHand = false)
    {
        if (joints.Length != (int)HandJoint.Count)
            throw new ArgumentException("A hand skeleton has 26 joints");

        SetRoot(rootPosition, rootRotation);
        floatQ inverse = rootRotation.Inverse;

        float confidence = 0f;
        for (int j = 0; j < joints.Length; j++)
        {
            ref readonly var joint = ref joints[j];
            float3 local = inverse * (joint.Position - rootPosition);
            floatQ rotation = (inverse * joint.Rotation).Normalized;
            switch ((HandJoint)j)
            {
                case HandJoint.Palm:
                    SetPalm(local, rotation);
                    break;
                case HandJoint.Wrist:
                    SetWrist(local, rotation);
                    break;
                default:
                    int segment = j - (int)HandJoint.ThumbMetacarpal;
                    if (KeepsLastGood(segment, in joint, deltaTime))
                        SetSegment(segment, _goodPositions[segment], _goodRotations[segment], _segments[segment].Radius);
                    else
                        SetSegment(segment, local, rotation, joint.Radius > 0f ? joint.Radius : HandPoseSynth.DefaultJointRadius);
                    if (JointConfidence(in joint) >= 1f)
                    {
                        _goodPositions[segment] = local;
                        _goodRotations[segment] = rotation;
                        _haveGood[segment] = true;
                    }
                    break;
            }
            confidence += JointConfidence(in joint);
        }

        Confidence = confidence / joints.Length;
        TracksMetacarpals = true;
        Feed = HandFeed.RuntimeSkeleton;
        CameraHand = cameraHand;
        UpdateHeldWrist(controllerInHand, settleWrist, deltaTime);
        SetTracking(true);
        RefreshHandSpace();
        if (controllerInHand && !cameraHand)
            RetargetFingersFromFlexion();
        MeasureStrengths();
    }

    // controller estimate through the same preset and curl model, against the given root
    public void ApplySynthesized(in ControllerHandInputs inputs, float3 rootPosition, floatQ rootRotation)
    {
        SetRoot(rootPosition, rootRotation);
        HandPoseSynth.Estimate(in inputs, Side, _curl, _splay);
        HandPoseSynth.Synthesize(Side, _curl, _splay, _scratchPositions, _scratchRotations);
        for (int i = 0; i < HandPoseSynth.SegmentCount; i++)
            SetSegment(i, _scratchPositions[i], _scratchRotations[i]);
        SetPalm(HandPoseSynth.PalmPosition(Side), HandPoseSynth.PalmRotation(Side));
        SetWrist(HandPoseSynth.WristPosition(Side), HandPoseSynth.WristRotation(Side));

        Confidence = SynthesizedConfidence;
        TracksMetacarpals = true;
        Feed = HandFeed.Synthesized;
        CameraHand = false;
        SetTracking(true);
        RefreshHandSpace();
        MeasureStrengths();
    }

    private void UpdateHeldWrist(bool held, bool settle, float deltaTime)
    {
        ControllerInHand = held;
        if (held)
        {
            if (!_heldWristKnown)
            {
                _heldWristPosition = WristLocalPosition;
                _heldWristRotation = WristLocalRotation;
                _heldWristKnown = true;
                _heldBlend = 1f;
            }
            else if (settle && deltaTime > 0f)
            {
                float t = 1f - MathF.Exp(-deltaTime / HeldWristSettleSeconds);
                _heldWristPosition = float3.Lerp(_heldWristPosition, WristLocalPosition, t);
                _heldWristRotation = floatQ.Slerp(_heldWristRotation, WristLocalRotation, t).Normalized;
            }
        }
        float step = HeldBlendRate * MathF.Max(deltaTime, 0f);
        _heldBlend = held ? MathF.Min(1f, _heldBlend + step) : MathF.Max(0f, _heldBlend - step);
    }

    // a different controller sits differently in the hand, the next skeleton frame re-reads the wrist
    public void ForgetHeldWrist()
    {
        _heldWristKnown = false;
        _heldBlend = 0f;
        ControllerInHand = false;
    }

    // re-expresses every segment and the palm in poser hand space off the current wrist
    public void RefreshHandSpace()
    {
        HandFrameRotation = (WristLocalRotation * HalfTurnAboutY).Normalized;
        floatQ inverse = HandFrameRotation.Inverse;
        float3 origin = WristLocalPosition;
        for (int i = 0; i < _segments.Length; i++)
        {
            var segment = _segments[i];
            segment.HandSpacePosition = inverse * (segment.LocalPosition - origin);
            segment.HandSpaceRotation = (inverse * segment.LocalRotation * HalfTurnAboutY).Normalized;
        }
        PalmHandSpacePosition = inverse * (PalmLocalPosition - origin);
        PalmHandSpaceRotation = (inverse * PalmLocalRotation * HalfTurnAboutY).Normalized;
    }

    // CONTROLLER SKELETONS
    // a skeleton the runtime builds off a held controller is an animation the buttons drive. read against its wrist
    // the fingers sit rolled 15-30 degrees off their own hinges, fan toward the little finger and close on a slant, so
    // a worn avatar's fingers came out twisted and bent sideways in every grip (issue 403). turning the fan back by a
    // few degrees left the twist and the slant. only how far each joint bends is kept, laid on the open hand's own
    // fingers with the runtime's knuckles and bone lengths. the thumb stays as the runtime has it - xlinka
    private const float MostBend = 1.9f;
    private const float MostLift = -0.35f;

    private void RetargetFingersFromFlexion()
    {
        Span<float3> positions = _scratchPositions;
        Span<floatQ> rotations = _scratchRotations;
        HandPoseSynth.OpenPose(Side, positions, rotations);
        HandPoseSynth.ToHierarchy(positions, rotations);
        // a knuckle closes from the wrist's forward, the runtime's metacarpals are arched and fanned - xlinka
        float3 wristForward = WristLocalRotation * float3.Backward;
        foreach (var finger in this)
        {
            if (finger.Type == FingerType.Thumb || finger.Intermediate is not { } intermediate)
                continue;
            var proximal = finger.Proximal;
            var distal = finger.Distal;
            float3 first = intermediate.LocalPosition - proximal.LocalPosition;
            float3 second = distal.LocalPosition - intermediate.LocalPosition;
            Bend(rotations, proximal, wristForward, first);
            Bend(rotations, intermediate, first, second);
            Bend(rotations, distal, second, finger.Tip.LocalPosition - distal.LocalPosition);
        }
        HandPoseSynth.ToFlat(positions, rotations);

        floatQ openInverse = (HandPoseSynth.WristRotation(Side) * HalfTurnAboutY).Normalized.Inverse;
        foreach (var finger in this)
        {
            if (finger.Type == FingerType.Thumb || finger.Intermediate == null)
                continue;
            finger.Metacarpal.HandSpaceRotation = (openInverse * _scratchRotations[finger.Metacarpal.Index] * HalfTurnAboutY).Normalized;
            float3 at = finger.Proximal.HandSpacePosition;
            for (var segment = finger.Proximal; segment != null; segment = segment.NextSegment)
            {
                var turn = (openInverse * _scratchRotations[segment.Index] * HalfTurnAboutY).Normalized;
                var next = segment.NextSegment;
                float length = next == null ? 0f : float3.Distance(next.LocalPosition, segment.LocalPosition);
                segment.HandSpacePosition = at;
                segment.HandSpaceRotation = turn;
                at += turn * float3.Forward * length;
            }
        }
    }

    // the bend at a joint in the runtime's own bending plane, about the joint's -X from the bone before to this one,
    // anything sideways dropped. palm-ward is positive like HandPoseSynth.CurlRotation, either hand - xlinka
    private static void Bend(Span<floatQ> hierarchical, HandSegment segment, float3 before, float3 after)
    {
        float3 hinge = segment.LocalRotation * float3.Left;
        before -= hinge * float3.Dot(before, hinge);
        after -= hinge * float3.Dot(after, hinge);
        if (before.LengthSquared < 1e-12f || after.LengthSquared < 1e-12f)
            return;
        float angle = MathF.Atan2(float3.Dot(float3.Cross(before, after), hinge), float3.Dot(before, after));
        if (!float.IsFinite(angle))
            return;
        hierarchical[segment.Index] *= HandPoseSynth.CurlRotation(System.Math.Clamp(angle, MostLift, MostBend));
    }

    // positions-only feeds. -Z toward the next segment, tip keeps its bones heading
    // +Y carried down the chain from the metacarpals back-of-hand
    public void ComputeRotationsFromPositions()
    {
        foreach (var finger in this)
        {
            float3 up = finger.Type == FingerType.Thumb ? float3.Up : HandPoseSynth.BackOfHand(Side);
            foreach (var segment in finger)
            {
                var previous = segment.PreviousSegment;
                var next = segment.NextSegment;
                float3 to = next != null
                    ? next.LocalPosition - segment.LocalPosition
                    : segment.LocalPosition - previous!.LocalPosition;
                if (previous != null)
                    up = previous.LocalRotation * float3.Up;
                var frame = HandPoseSynth.FrameFromForwardUp(to, up);
                SetSegment(segment.Index, segment.LocalPosition, frame, segment.Radius);
            }
        }
        RefreshHandSpace();
    }

    // a finger joint the runtime cant see, behind the hand or out of camera view, holds its last seen pose against
    // the hand for half a second, after that the runtimes own guess beats a stale pose. a joint with no data at all
    // holds the last seen for as long as that lasts -xlinka
    private const float HoldUnseenSeconds = 0.5f;
    private readonly float3[] _goodPositions = new float3[HandPoseSynth.SegmentCount];
    private readonly floatQ[] _goodRotations = new floatQ[HandPoseSynth.SegmentCount];
    private readonly bool[] _haveGood = new bool[HandPoseSynth.SegmentCount];
    private readonly float[] _unseenFor = new float[HandPoseSynth.SegmentCount];

    private bool KeepsLastGood(int segment, in HandJointSample joint, float deltaTime)
    {
        float confidence = JointConfidence(in joint);
        if (confidence >= 1f)
        {
            _unseenFor[segment] = 0f;
            return false;
        }
        _unseenFor[segment] += MathF.Max(deltaTime, 0f);
        return _haveGood[segment] && (confidence <= 0f || _unseenFor[segment] < HoldUnseenSeconds);
    }

    private static float JointConfidence(in HandJointSample joint)
    {
        if (!joint.PositionValid || !joint.OrientationValid)
            return 0f;
        return joint.PositionTracked && joint.OrientationTracked ? 1f : 0.5f;
    }

    private void MeasureStrengths()
    {
        var reference = ReferenceFor(Side);
        float3 palm = PalmLocalPosition;
        float span = KnuckleSpan(_segments);
        float scale = span > 1e-6f ? span / reference.KnuckleSpan : 1f;

        float grab = 0f;
        for (int f = (int)FingerType.Index; f <= (int)FingerType.Pinky; f++)
        {
            var finger = this[(FingerType)f];
            float reach = float3.Distance(finger.Tip.LocalPosition, palm) / scale;
            float open = reference.OpenReach[f];
            float closed = reference.ClosedReach[f];
            float range = open - closed;
            grab += range > 1e-6f ? System.Math.Clamp((open - reach) / range, 0f, 1f) : 0f;
        }
        GrabStrength = grab / 4f;

        float pinchDistance = float3.Distance(Thumb.Tip.LocalPosition, Index.Tip.LocalPosition) / scale;
        float contact = (Thumb.Tip.Radius + Index.Tip.Radius) / scale;
        float pinchRange = reference.OpenPinch - contact;
        PinchStrength = pinchRange > 1e-6f
            ? System.Math.Clamp((reference.OpenPinch - pinchDistance) / pinchRange, 0f, 1f)
            : 0f;
        UpdatePinchGrab();
    }

    // PINCH GRAB
    // a hand the runtime tracks itself with no controller in it grabs on a firm pinch with good tracking, on at 0.75
    // with confidence over 0.5, off under 0.6 so a pinch held near the line doesnt grab and drop every frame
    // a held controller and the synthesized hand grab with the controllers own buttons -xlinka
    private const float PinchGrabOn = 0.75f;
    private const float PinchGrabOff = 0.6f;
    private const float PinchGrabConfidence = 0.5f;

    public bool PinchGrab { get; private set; }

    // where a pinch grabs, root relative, the index tip else the index distal else the palm
    public float3 PinchPoint
    {
        get
        {
            if (Index.Tip.IsTracking)
                return Index.Tip.LocalPosition;
            if (Index.Distal.IsTracking)
                return Index.Distal.LocalPosition;
            return PalmLocalPosition;
        }
    }

    private void UpdatePinchGrab()
    {
        bool able = IsTracking && Feed == HandFeed.RuntimeSkeleton && !ControllerInHand;
        if (!PinchGrab)
            PinchGrab = able && PinchStrength > PinchGrabOn && Confidence > PinchGrabConfidence;
        else if (!able || PinchStrength < PinchGrabOff)
            PinchGrab = false;
    }

    private static float KnuckleSpan(HandSegment[] segments)
    {
        int index = HandPoseSynth.IndexOf(FingerType.Index, FingerSegmentType.Proximal);
        int pinky = HandPoseSynth.IndexOf(FingerType.Pinky, FingerSegmentType.Proximal);
        return float3.Distance(segments[index].LocalPosition, segments[pinky].LocalPosition);
    }

    private static StrengthReference ReferenceFor(Chirality side)
    {
        var existing = References[(int)side];
        if (existing != null)
            return existing;

        var built = new StrengthReference();
        Span<float3> positions = stackalloc float3[HandPoseSynth.SegmentCount];
        Span<floatQ> rotations = stackalloc floatQ[HandPoseSynth.SegmentCount];
        Span<float> curl = stackalloc float[HandPoseSynth.FingerCount];
        Span<float> splay = stackalloc float[HandPoseSynth.FingerCount];
        float3 palm = HandPoseSynth.PalmPosition(side);

        HandPoseSynth.Synthesize(side, curl, splay, positions, rotations);
        built.KnuckleSpan = float3.Distance(
            positions[HandPoseSynth.IndexOf(FingerType.Index, FingerSegmentType.Proximal)],
            positions[HandPoseSynth.IndexOf(FingerType.Pinky, FingerSegmentType.Proximal)]);
        for (int f = 0; f < HandPoseSynth.FingerCount; f++)
            built.OpenReach[f] = float3.Distance(positions[HandPoseSynth.IndexOf((FingerType)f, FingerSegmentType.Tip)], palm);
        built.OpenPinch = float3.Distance(
            positions[HandPoseSynth.IndexOf(FingerType.Thumb, FingerSegmentType.Tip)],
            positions[HandPoseSynth.IndexOf(FingerType.Index, FingerSegmentType.Tip)]);

        curl.Fill(1f);
        HandPoseSynth.Synthesize(side, curl, splay, positions, rotations);
        for (int f = 0; f < HandPoseSynth.FingerCount; f++)
            built.ClosedReach[f] = float3.Distance(positions[HandPoseSynth.IndexOf((FingerType)f, FingerSegmentType.Tip)], palm);

        References[(int)side] = built;
        return built;
    }
}
