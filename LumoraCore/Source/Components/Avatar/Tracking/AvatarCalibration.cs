// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Components.Avatar.IK;
using Lumora.Core.Input;
using Lumora.Core.Math;

namespace Lumora.Core.Components.Avatar;

// bone rotations are arbitrary bollocks per model so reference frames rebuild from body geometry not bone rotation
public static class AvatarCalibration
{
    // avatar root local space
    public struct RefPose
    {
        public bool Valid;
        public float3 LocalPosition;
        public floatQ LocalRotation;
    }

    // eyes sit a little in front of the head bone
    private const float ViewForwardOffset = 0.06f;

    public static readonly float3 ToolAnchorGripOffset = new(0f, 0f, -0.15f);
    public static readonly float3 GrabAnchorGripOffset = new(0f, -0.02f, -0.075f);
    private const float AverageHandReach = 0.18f;

    // a hand with no finger bones is about this fraction of its forearm
    private const float HandReachOfForearm = 0.7f;
    private const float LastBoneOfSegmentBefore = 0.8f;

    // up along the spine, forward = facing (head breaks the tie), right = shoulder line
    // falls back to world axes / head facing when bones are missing
    public static bool TryComputeBodyAxes(HumanoidRig rig, out float3 up, out float3 right, out float3 forward)
    {
        up = float3.Up;
        right = float3.Right;
        forward = float3.Backward;
        if (rig == null)
            return false;

        var head = rig.TryGetBone(BodyNode.Head);
        if (head == null || head.IsDestroyed)
            return false;

        var hips = rig.TryGetBone(BodyNode.Hips);
        if (hips != null && !hips.IsDestroyed)
        {
            var u = head.GlobalPosition - hips.GlobalPosition;
            if (u.LengthSquared > 1e-6f)
                up = u.Normalized;
        }

        float3 fwd;
        var geometricFwd = rig.GuessForwardAxis();
        if (geometricFwd.HasValue && geometricFwd.Value.LengthSquared > 1e-6f)
        {
            fwd = geometricFwd.Value;
        }
        else
        {
            var leftUpper = rig.TryGetBone(BodyNode.LeftUpperArm);
            var rightUpper = rig.TryGetBone(BodyNode.RightUpperArm);
            if (leftUpper != null && rightUpper != null && !leftUpper.IsDestroyed && !rightUpper.IsDestroyed)
            {
                var r = rightUpper.GlobalPosition - leftUpper.GlobalPosition;   // toward the avatar's right
                right = r.LengthSquared > 1e-6f ? r.Normalized : float3.Right;
                fwd = float3.Cross(up, right);                                  // points out the front
            }
            else
            {
                fwd = head.GlobalRotation * float3.Backward;
            }
        }
        if (fwd.LengthSquared < 1e-6f)
            fwd = float3.Backward;
        fwd = fwd.Normalized;

        forward = fwd;
        right = float3.Cross(forward, up);
        right = right.LengthSquared > 1e-6f ? right.Normalized : float3.Right;
        return true;
    }

    // world up, unless the avatar stands along the gravity its user has been turned to
    private static float3 StandingUp(Slot avatarRoot, HumanoidRig rig)
    {
        var person = avatarRoot.ActiveUserRoot ?? avatarRoot.World?.LocalUser?.Root;
        float3 up = person?.PersonUp ?? float3.Up;
        if (float3.Dot(up, float3.Up) > 0.9999f || !TryComputeBodyAxes(rig, out var body, out _, out _))
            return float3.Up;
        return float3.Dot(body, up) > 0.7f ? up : float3.Up;
    }

    public static bool AlignAvatarFacing(Slot avatarRoot, HumanoidRig rig)
    {
        if (avatarRoot == null || avatarRoot.IsDestroyed || rig == null || rig.IsDestroyed)
            return false;

        float3 standing = StandingUp(avatarRoot, rig);
        if (standing == float3.Up)
            return AlignFacing(avatarRoot, rig);

        // the rig measures against +Y, so an avatar standing along turned gravity gets rotated there to be measured
        var carry = CharacterMotion.Swing(standing, float3.Up, avatarRoot.GlobalRotation * float3.Backward);
        avatarRoot.GlobalRotation = (carry * avatarRoot.GlobalRotation).Normalized;
        bool turned = AlignFacing(avatarRoot, rig);
        avatarRoot.GlobalRotation = (carry.Inverse * avatarRoot.GlobalRotation).Normalized;
        return turned;
    }

    private static bool AlignFacing(Slot avatarRoot, HumanoidRig rig)
    {
        var geom = rig.GuessForwardAxis();
        if (!geom.HasValue || geom.Value.LengthSquared < 1e-6f)
            return false;

        // about the roots own up not the worlds. the equip zeroes the roots turn under the wearer so only a turn
        // about its own up leaves the body standing on it. a root spawned tilted, saved in a hand, turned about the
        // worlds up tips the body over inside it and the equip measures and wears the bloody thing lying down -xlinka
        float3 up = avatarRoot.GlobalRotation * float3.Up;
        if (up.LengthSquared < 1e-8f)
            return false;
        up = up.Normalized;
        float3 front = geom.Value;
        front -= up * float3.Dot(front, up);
        float3 rootFwd = avatarRoot.GlobalRotation * float3.Backward;
        rootFwd -= up * float3.Dot(rootFwd, up);
        if (front.LengthSquared < 1e-6f || rootFwd.LengthSquared < 1e-6f)
            return false;
        front = front.Normalized;
        rootFwd = rootFwd.Normalized;

        float delta = System.MathF.Atan2(float3.Dot(float3.Cross(rootFwd, front), up), float3.Dot(rootFwd, front));
        if (System.MathF.Abs(delta) < 0.01f)
            return false;

        var restore = new System.Collections.Generic.List<(Slot child, float3 pos, floatQ rot)>();
        foreach (var child in avatarRoot.Children)
        {
            if (child != null && !child.IsDestroyed)
                restore.Add((child, child.GlobalPosition, child.GlobalRotation));
        }
        // the stored front is in the rig's frame, and that frame is about to turn under a body that does not
        var stored = rig.WorldForwardAxis;

        avatarRoot.GlobalRotation = floatQ.AxisAngleRad(up, delta) * avatarRoot.GlobalRotation;

        foreach (var (child, pos, rot) in restore)
        {
            child.GlobalPosition = pos;
            child.GlobalRotation = rot;
        }
        if (stored is { } facing)
            rig.StoreForwardAxis(facing);

        Lumora.Core.Logging.Logger.Debug(
            $"[IK-FACING-ALIGN] root '{avatarRoot.SlotName.Value}' frame yawed {delta * 180f / System.MathF.PI:F1} deg " +
            $"onto body front={front} (root forward was {rootFwd}); world appearance unchanged");
        return true;
    }

    private const float TippedCos = 0.99996f;      // about half a degree
    private const float ReferencesDrift = 0.01f;   // m the references container may sit off the root and still be its own

    // remove tilt baked into a held avatar while preserving its facing yaw - xlinka
    public static bool StandUpInRoot(Slot avatarRoot)
    {
        var references = avatarRoot?.FindChild("AvatarReferences", recursive: false);
        if (references == null || references.IsDestroyed)
            return false;
        float scale = System.MathF.Abs(avatarRoot!.GlobalScale.y);
        if (references.LocalPosition.Value.Length * scale > ReferencesDrift)
            return false;
        float3 tipped = references.LocalRotation.Value.Normalized * float3.Up;
        if (tipped.LengthSquared < 1e-8f || float3.Dot(tipped.Normalized, float3.Up) > TippedCos)
            return false;

        var back = CharacterMotion.Swing(tipped.Normalized, float3.Up, float3.Backward).Normalized;
        foreach (var child in avatarRoot.Children)
        {
            if (child == null || child.IsDestroyed)
                continue;
            child.LocalPosition.Value = back * child.LocalPosition.Value;
            child.LocalRotation.Value = (back * child.LocalRotation.Value).Normalized;
        }
        Lumora.Core.Logging.Logger.Log(
            $"AvatarCalibration: '{avatarRoot.SlotName.Value}' stood back up inside its root, " +
            $"{System.MathF.Acos(System.Math.Clamp(float3.Dot(tipped.Normalized, float3.Up), -1f, 1f)) * 180f / System.MathF.PI:F1} deg of tilt from an earlier equip");
        return true;
    }

    public static RefPose ComputeView(Slot avatarRoot, HumanoidRig rig, QuadrupedRig? quadruped = null)
    {
        quadruped ??= OwnParts.Component<QuadrupedRig>(avatarRoot);
        var head = quadruped?.TryGetBone(QuadNode.Head) ?? rig?.TryGetBone(BodyNode.Head);
        if (avatarRoot == null || head == null || head.IsDestroyed)
            return default;

        TryComputeBodyAxes(rig!, out _, out _, out var forward);
        if (quadruped != null)
            forward = quadruped.BodyForward;
        float3 flat = Flatten(forward);
        var left = rig?.TryGetBone(BodyNode.LeftEye);
        var right = rig?.TryGetBone(BodyNode.RightEye);
        float3 worldPos;
        if (left is { IsDestroyed: false } && right is { IsDestroyed: false })
            worldPos = (left.GlobalPosition + right.GlobalPosition) * 0.5f;
        else if ((left ?? right) is { IsDestroyed: false } eye)
        {
            var across = float3.Cross(flat, float3.Up);
            worldPos = eye.GlobalPosition - across * float3.Dot(eye.GlobalPosition - head.GlobalPosition, across);
        }
        else
        {
            float scale = System.MathF.Abs(avatarRoot.GlobalScale.y);
            worldPos = head.GlobalPosition + (flat * ViewForwardOffset + float3.Up * 0.07f) * scale;
        }
        return ToLocal(avatarRoot, worldPos, BuildRotation(flat, float3.Up));
    }

    public static RefPose ComputeViewFromHeadProxy(Slot avatarRoot, HumanoidRig rig)
    {
        var proxy = FindSeatedHeadProxy(avatarRoot);
        if (proxy == null || rig?.TryGetBone(BodyNode.Head) == null)
            return default;

        // a package head proxy looks down its -Z since imports mirror Z, one saved under the old X mirror looks down +Z
        // so the body front picks the side, a view turned round puts the head bone in front of the eyes - xlinka
        float3 facing = Flatten(proxy.GlobalRotation * float3.Backward);
        if (TryComputeBodyAxes(rig, out _, out _, out var body) && float3.Dot(facing, Flatten(body)) < 0f)
            facing = -facing;
        return ToLocal(avatarRoot, proxy.GlobalPosition, BuildRotation(facing, float3.Up));
    }

    private static Slot? FindSeatedHeadProxy(Slot avatarRoot)
    {
        if (avatarRoot == null || avatarRoot.IsDestroyed)
            return null;
        foreach (var driver in OwnParts.Components<AvatarPoseDriver>(avatarRoot))
        {
            if (driver.IsDestroyed || driver.Node.Value != BodyNode.Head || driver.Slot == null || driver.Slot.IsDestroyed)
                continue;
            var target = driver.Slot.FindChild("Target", recursive: false);
            if (target != null && !target.IsDestroyed)
                return driver.Slot;
        }
        return null;
    }

    public static RefPose ComputeQuadBone(Slot avatarRoot, QuadrupedRig rig, QuadNode node)
    {
        var bone = rig.TryGetBone(node);
        return bone == null || bone.IsDestroyed ? default
            : ToLocal(avatarRoot, bone.GlobalPosition, BuildRotation(Flatten(rig.BodyForward), float3.Up));
    }

    public static Slot AutoPlaceQuadReferences(Slot avatarRoot, QuadrupedRig rig, HumanoidRig? faceRig)
    {
        var existing = avatarRoot.FindChild("AvatarReferences", recursive: false);
        if (existing != null && !existing.IsDestroyed)
            existing.Destroy();
        var root = avatarRoot.AddSlot("AvatarReferences");
        Place(root, AvatarReferenceKind.View, "View", ComputeView(avatarRoot, faceRig!, rig));
        Place(root, AvatarReferenceKind.Pelvis, "Pelvis", ComputeQuadBone(avatarRoot, rig, QuadNode.Pelvis));
        Place(root, AvatarReferenceKind.FrontLeftPaw, "FrontLeftPaw", ComputeQuadBone(avatarRoot, rig, QuadNode.FrontLeftPaw));
        Place(root, AvatarReferenceKind.FrontRightPaw, "FrontRightPaw", ComputeQuadBone(avatarRoot, rig, QuadNode.FrontRightPaw));
        Place(root, AvatarReferenceKind.RearLeftPaw, "RearLeftPaw", ComputeQuadBone(avatarRoot, rig, QuadNode.RearLeftPaw));
        Place(root, AvatarReferenceKind.RearRightPaw, "RearRightPaw", ComputeQuadBone(avatarRoot, rig, QuadNode.RearRightPaw));
        return root;
    }

    // the wearers view, hands and tool anchors, then the four paws which key the legs if the body gets mapped again
    public static Slot AutoPlaceTaurReferences(Slot avatarRoot, QuadrupedRig rig, HumanoidRig upper)
    {
        var root = AutoPlaceReferences(avatarRoot, upper, feet: false, pelvis: false);
        if (root == null || rig == null)
            return root!;
        Place(root, AvatarReferenceKind.FrontLeftPaw, "FrontLeftPaw", ComputeQuadBone(avatarRoot, rig, QuadNode.FrontLeftPaw));
        Place(root, AvatarReferenceKind.FrontRightPaw, "FrontRightPaw", ComputeQuadBone(avatarRoot, rig, QuadNode.FrontRightPaw));
        Place(root, AvatarReferenceKind.RearLeftPaw, "RearLeftPaw", ComputeQuadBone(avatarRoot, rig, QuadNode.RearLeftPaw));
        Place(root, AvatarReferenceKind.RearRightPaw, "RearRightPaw", ComputeQuadBone(avatarRoot, rig, QuadNode.RearRightPaw));
        return root;
    }

    // grip frame is -Z toward fingers and +Y toward the thumb
    // use all knuckles for forward and body forward as the final roll fallback - xlinka
    public static RefPose ComputeHandGrip(Slot avatarRoot, HumanoidRig rig, bool rightSide)
        => ComputeHandGripCore(avatarRoot, rig, rightSide, thumbFirstBodyUp: false, oneKnuckle: false);

    // previous generator, same frame on the middle knuckle alone. kept for the same reason as the next one
    private static RefPose ComputeOneKnuckleHandGrip(Slot avatarRoot, HumanoidRig rig, bool rightSide)
        => ComputeHandGripCore(avatarRoot, rig, rightSide, thumbFirstBodyUp: false, oneKnuckle: true);

    // older generator, thumb bone first, knuckle line second, body UP for a fingerless hand
    // kept exactly so UpgradeLegacyHandReferences can recognise its markers, never used for new ones
    private static RefPose ComputeThumbFirstHandGrip(Slot avatarRoot, HumanoidRig rig, bool rightSide)
        => ComputeHandGripCore(avatarRoot, rig, rightSide, thumbFirstBodyUp: true, oneKnuckle: true);

    private static RefPose ComputeHandGripCore(Slot avatarRoot, HumanoidRig rig, bool rightSide, bool thumbFirstBodyUp, bool oneKnuckle)
    {
        var side = rightSide ? Chirality.Right : Chirality.Left;
        var hand = rig?.TryGetBone(side.HandNode());
        if (avatarRoot == null || hand == null || hand.IsDestroyed)
            return default;

        var lower = rig!.TryGetBone(rightSide ? BodyNode.RightLowerArm : BodyNode.LeftLowerArm);
        var middle = FirstBone(rig, new[] {
            FingerType.Middle.ComposeFinger(FingerSegmentType.Proximal, side),
            FingerType.Ring.ComposeFinger(FingerSegmentType.Proximal, side) });
        var thumb = FirstBone(rig, new[] {
            FingerType.Thumb.ComposeFinger(FingerSegmentType.Proximal, side),
            FingerType.Thumb.ComposeFinger(FingerSegmentType.Metacarpal, side),
            FingerType.Thumb.ComposeFinger(FingerSegmentType.Distal, side) });
        var index = rig.TryGetBone(FingerType.Index.ComposeFinger(FingerSegmentType.Proximal, side));
        var pinky = rig.TryGetBone(FingerType.Pinky.ComposeFinger(FingerSegmentType.Proximal, side));

        float3 origin = hand.GlobalPosition;
        float3 forward = !oneKnuckle && KnuckleAxis(rig, side, origin) is { } knuckles ? knuckles
            : middle != null ? middle.GlobalPosition - origin
            : lower != null && !lower.IsDestroyed ? origin - lower.GlobalPosition
            : hand.GlobalRotation * float3.Backward;
        if (forward.LengthSquared < 1e-10f)
            forward = hand.GlobalRotation * float3.Backward;
        forward = forward.Normalized;

        float3 knuckleAxis = index != null && pinky != null && !index.IsDestroyed && !pinky.IsDestroyed
            ? Reject(index.GlobalPosition - pinky.GlobalPosition, forward)
            : float3.Zero;
        float3 thumbBoneAxis = thumb != null ? Reject(thumb.GlobalPosition - origin, forward) : float3.Zero;

        float3 thumbAxis;
        if (thumbFirstBodyUp)
        {
            thumbAxis = thumbBoneAxis.LengthSquared >= 1e-10f ? thumbBoneAxis : knuckleAxis;
            if (thumbAxis.LengthSquared < 1e-10f)
            {
                TryComputeBodyAxes(rig, out var up, out _, out _);
                thumbAxis = Reject(up, forward);
            }
        }
        else
        {
            thumbAxis = knuckleAxis.LengthSquared >= 1e-10f ? knuckleAxis : thumbBoneAxis;
            if (thumbAxis.LengthSquared < 1e-10f)
            {
                TryComputeBodyAxes(rig, out _, out _, out var bodyForward);
                thumbAxis = Reject(bodyForward, forward);
            }
        }
        if (thumbAxis.LengthSquared < 1e-10f)
            thumbAxis = avatarRoot.GlobalRotation * float3.Backward;

        // roll about the pointing axis explicitly, an unconstrained 180 degree FromToRotation can pick any bloody
        // axis it likes and flip the fingers on a palm-down rest pose
        var swing = FabrikSolver.FromToRotation(float3.Backward, forward);
        var currentUp = swing * float3.Up;
        thumbAxis = (thumbAxis - forward * float3.Dot(thumbAxis, forward)).Normalized;
        float roll = System.MathF.Atan2(float3.Dot(forward, float3.Cross(currentUp, thumbAxis)),
            float3.Dot(currentUp, thumbAxis));
        var rotation = (floatQ.AxisAngleRad(forward, roll) * swing).Normalized;
        return ToLocal(avatarRoot, origin, rotation);
    }

    // tool point at the fingertips
    public static RefPose ComputeToolAnchor(Slot avatarRoot, HumanoidRig rig, bool rightSide, in RefPose grip)
    {
        if (!grip.Valid || avatarRoot == null || avatarRoot.IsDestroyed)
            return default;
        float3 origin = avatarRoot.LocalPointToGlobal(grip.LocalPosition);
        floatQ rotation = avatarRoot.LocalRotationToGlobal(grip.LocalRotation);
        float reach = MeasureHandReach(avatarRoot, rig, rightSide, origin, rotation * float3.Backward);
        return ToLocal(avatarRoot, origin + rotation * float3.Backward * reach, rotation);
    }

    // grab point in the palm, same proportion on any hand size
    public static RefPose ComputeGrabAnchor(Slot avatarRoot, HumanoidRig rig, bool rightSide, in RefPose grip)
    {
        if (!grip.Valid || avatarRoot == null || avatarRoot.IsDestroyed)
            return default;
        float3 origin = avatarRoot.LocalPointToGlobal(grip.LocalPosition);
        floatQ rotation = avatarRoot.LocalRotationToGlobal(grip.LocalRotation);
        float reach = MeasureHandReach(avatarRoot, rig, rightSide, origin, rotation * float3.Backward);
        return ToLocal(avatarRoot, origin + rotation * (GrabAnchorGripOffset * (reach / AverageHandReach)), rotation);
    }

    // world metres wrist to longest fingertip along the grip forward, to the knuckle then the bones laid straight so
    // a curled import measures like an open hand
    // a rig ending at the distal has no fingertip joint so that bone gets a share of the one before it
    private static float MeasureHandReach(Slot avatarRoot, HumanoidRig rig, bool rightSide, in float3 origin, in float3 forward)
    {
        var side = rightSide ? Chirality.Right : Chirality.Left;
        float best = 0f;
        foreach (var finger in new[] { FingerType.Index, FingerType.Middle, FingerType.Ring, FingerType.Pinky })
        {
            var proximal = rig?.TryGetBone(finger.ComposeFinger(FingerSegmentType.Proximal, side));
            if (proximal == null || proximal.IsDestroyed)
                continue;
            float length = 0f, last = 0f;
            bool hasTip = false;
            var previous = proximal;
            foreach (var segment in new[] { FingerSegmentType.Intermediate, FingerSegmentType.Distal, FingerSegmentType.Tip })
            {
                var bone = rig!.TryGetBone(finger.ComposeFinger(segment, side));
                if (bone == null || bone.IsDestroyed)
                    continue;
                last = float3.Distance(previous.GlobalPosition, bone.GlobalPosition);
                length += last;
                previous = bone;
                hasTip = segment == FingerSegmentType.Tip;
            }
            if (!hasTip)
                length += last * LastBoneOfSegmentBefore;
            if (length <= 0f)
                continue;
            best = System.MathF.Max(best, float3.Dot(proximal.GlobalPosition - origin, forward) + length);
        }
        if (best > 0f)
            return best;

        var lower = rig?.TryGetBone(rightSide ? BodyNode.RightLowerArm : BodyNode.LeftLowerArm);
        var hand = rig?.TryGetBone(side.HandNode());
        if (lower != null && hand != null && !lower.IsDestroyed && !hand.IsDestroyed)
        {
            float forearm = float3.Distance(lower.GlobalPosition, hand.GlobalPosition);
            if (forearm > 1e-4f)
                return forearm * HandReachOfForearm;
        }
        return AverageHandReach * System.MathF.Abs(avatarRoot.GlobalScale.y);
    }

    private static float3? KnuckleAxis(HumanoidRig rig, Chirality side, in float3 origin)
    {
        float3 sum = float3.Zero;
        int count = 0;
        foreach (var finger in new[] { FingerType.Index, FingerType.Middle, FingerType.Ring, FingerType.Pinky })
        {
            var knuckle = rig.TryGetBone(finger.ComposeFinger(FingerSegmentType.Proximal, side));
            if (knuckle == null || knuckle.IsDestroyed)
                continue;
            sum += knuckle.GlobalPosition - origin;
            count++;
        }
        return count >= 2 && sum.LengthSquared > 1e-10f ? sum : null;
    }

    // match only exact generated poses, existing imports repair on equip without stomping creator adjustments
    public static void UpgradeLegacyHandReferences(Slot avatarRoot, HumanoidRig rig)
    {
        var root = avatarRoot.FindChild("AvatarReferences", recursive: false);
        if (root == null || root.IsDestroyed)
            return;
        foreach (bool rightSide in new[] { false, true })
        {
            var kind = rightSide ? AvatarReferenceKind.RightHandGrip : AvatarReferenceKind.LeftHandGrip;
            var marker = root.FindChild(kind.ToString(), recursive: false);
            if (marker?.GetComponent<AvatarReferencePoint>()?.Kind.Value != kind)
                continue;
            var oldPose = ComputeLegacyHandGrip(avatarRoot, rig, rightSide);
            if (!Matches(marker, oldPose))
            {
                oldPose = ComputeThumbFirstHandGrip(avatarRoot, rig, rightSide);
                if (!Matches(marker, oldPose))
                {
                    oldPose = ComputeOneKnuckleHandGrip(avatarRoot, rig, rightSide);
                    if (!Matches(marker, oldPose))
                        continue;
                }
            }
            var newPose = ComputeHandGrip(avatarRoot, rig, rightSide);
            if (!newPose.Valid || Matches(marker, newPose))
                continue;
            Logging.Logger.Debug($"AvatarCalibration: {(rightSide ? "right" : "left")} hand grip on '{avatarRoot.SlotName.Value}' was a generated marker from an older grip rule; re-placed with the current one");

            UpgradeAnchor(rightSide ? AvatarReferenceKind.RightHandToolAnchor : AvatarReferenceKind.LeftHandToolAnchor, ToolAnchorGripOffset);
            UpgradeAnchor(rightSide ? AvatarReferenceKind.RightHandGrabAnchor : AvatarReferenceKind.LeftHandGrabAnchor, GrabAnchorGripOffset);
            Apply(marker, newPose);

            void UpgradeAnchor(AvatarReferenceKind anchorKind, float3 offset)
            {
                var anchor = root.FindChild(anchorKind.ToString(), recursive: false);
                if (anchor?.GetComponent<AvatarReferencePoint>()?.Kind.Value == anchorKind
                    && Matches(anchor, OffsetInPose(oldPose, offset)))
                    Apply(anchor, OffsetInPose(newPose, offset));
            }
        }

        foreach (bool rightSide in new[] { false, true })
        {
            var kind = rightSide ? AvatarReferenceKind.RightHandGrip : AvatarReferenceKind.LeftHandGrip;
            var marker = root.FindChild(kind.ToString(), recursive: false);
            if (marker?.GetComponent<AvatarReferencePoint>()?.Kind.Value != kind)
                continue;
            var grip = new RefPose
            {
                Valid = true,
                LocalPosition = avatarRoot.GlobalPointToLocal(marker.GlobalPosition),
                LocalRotation = avatarRoot.GlobalRotationToLocal(marker.GlobalRotation).Normalized,
            };
            MeasureAnchor(rightSide ? AvatarReferenceKind.RightHandToolAnchor : AvatarReferenceKind.LeftHandToolAnchor,
                ToolAnchorGripOffset, ComputeToolAnchor(avatarRoot, rig, rightSide, grip));
            MeasureAnchor(rightSide ? AvatarReferenceKind.RightHandGrabAnchor : AvatarReferenceKind.LeftHandGrabAnchor,
                GrabAnchorGripOffset, ComputeGrabAnchor(avatarRoot, rig, rightSide, grip));

            void MeasureAnchor(AvatarReferenceKind anchorKind, float3 offset, RefPose measured)
            {
                var anchor = root.FindChild(anchorKind.ToString(), recursive: false);
                if (!measured.Valid || anchor?.GetComponent<AvatarReferencePoint>()?.Kind.Value != anchorKind
                    || !anchor.LocalPosition.IsWriteAllowedQuietly() || !Matches(anchor, OffsetInPose(grip, offset)))
                    return;
                Apply(anchor, measured);
            }
        }

        bool Matches(Slot marker, RefPose pose)
            => pose.Valid
                && (avatarRoot.GlobalPointToLocal(marker.GlobalPosition) - pose.LocalPosition).LengthSquared < 1e-8f
                && System.Math.Abs(floatQ.Dot(avatarRoot.GlobalRotationToLocal(marker.GlobalRotation).Normalized,
                    pose.LocalRotation.Normalized)) > 0.999999f;
        void Apply(Slot marker, RefPose pose)
        {
            marker.GlobalPosition = avatarRoot.LocalPointToGlobal(pose.LocalPosition);
            marker.GlobalRotation = avatarRoot.LocalRotationToGlobal(pose.LocalRotation);
        }
    }

    private static RefPose ComputeLegacyHandGrip(Slot avatarRoot, HumanoidRig rig, bool rightSide)
    {
        var hand = rig?.TryGetBone(rightSide ? BodyNode.RightHand : BodyNode.LeftHand);
        if (avatarRoot == null || hand == null || hand.IsDestroyed)
            return default;

        var lower = rig!.TryGetBone(rightSide ? BodyNode.RightLowerArm : BodyNode.LeftLowerArm);
        var upper = rig.TryGetBone(rightSide ? BodyNode.RightUpperArm : BodyNode.LeftUpperArm);

        float3 handPos = hand.GlobalPosition;
        float3 pointDir;
        if (lower != null && !lower.IsDestroyed)
        {
            var d = handPos - lower.GlobalPosition;
            pointDir = d.LengthSquared > 1e-6f ? d.Normalized : hand.GlobalRotation * float3.Backward;
        }
        else
        {
            pointDir = hand.GlobalRotation * float3.Backward;
        }

        float3 palmNormal = float3.Up;
        var thumb = FirstBone(rig, rightSide
            ? new[] { BodyNode.RightThumb_Proximal, BodyNode.RightThumb_Metacarpal, BodyNode.RightThumb_Distal }
            : new[] { BodyNode.LeftThumb_Proximal, BodyNode.LeftThumb_Metacarpal, BodyNode.LeftThumb_Distal });
        if (thumb != null && !thumb.IsDestroyed)
        {
            var n = float3.Cross(pointDir, thumb.GlobalPosition - handPos);
            if (rightSide)
                n = -n;
            if (n.LengthSquared > 1e-6f)
                palmNormal = n.Normalized;
        }
        else if (upper != null && lower != null && !upper.IsDestroyed && !lower.IsDestroyed)
        {
            var a = lower.GlobalPosition - upper.GlobalPosition;
            var b = handPos - lower.GlobalPosition;
            var n = float3.Cross(a, b);
            if (rightSide)
                n = -n; // share the labeled-left roll so both grips are consistent on a labeled rig
            if (n.LengthSquared > 1e-6f)
                palmNormal = n.Normalized;
        }

        return ToLocal(avatarRoot, handPos, BuildRotation(pointDir, palmNormal));
    }

    // at the foot bone, flattened to face body forward on the ground
    public static RefPose ComputeFoot(Slot avatarRoot, HumanoidRig rig, bool rightSide)
    {
        var foot = rig?.TryGetBone(rightSide ? BodyNode.RightFoot : BodyNode.LeftFoot);
        if (avatarRoot == null || foot == null || foot.IsDestroyed)
            return default;

        TryComputeBodyAxes(rig!, out _, out _, out var forward);
        return ToLocal(avatarRoot, foot.GlobalPosition, BuildRotation(Flatten(forward), float3.Up));
    }

    // at the hips bone, flattened to body forward
    public static RefPose ComputePelvis(Slot avatarRoot, HumanoidRig rig)
    {
        var hips = rig?.TryGetBone(BodyNode.Hips);
        if (avatarRoot == null || hips == null || hips.IsDestroyed)
            return default;

        TryComputeBodyAxes(rig!, out _, out _, out var forward);
        return ToLocal(avatarRoot, hips.GlobalPosition, BuildRotation(Flatten(forward), float3.Up));
    }

    // straight-leg fit for a rig imported with bent knees. keeps the hips' horizontal placement and offset above the
    // thigh joints
    // lengths in world space so scale counts -xlinka
    public static RefPose ComputePelvisFromLegs(Slot avatarRoot, HumanoidRig rig)
    {
        var hips = rig?.TryGetBone(BodyNode.Hips);
        if (avatarRoot == null || hips is not { IsDestroyed: false })
            return default;
        float height = 0;
        int legs = 0;
        Measure(BodyNode.LeftUpperLeg, BodyNode.LeftLowerLeg, BodyNode.LeftFoot);
        Measure(BodyNode.RightUpperLeg, BodyNode.RightLowerLeg, BodyNode.RightFoot);
        if (legs == 0)
            return default;
        var position = hips.GlobalPosition;
        position.y = height / legs;
        TryComputeBodyAxes(rig!, out _, out _, out var forward);
        return ToLocal(avatarRoot, position, BuildRotation(Flatten(forward), float3.Up));

        void Measure(BodyNode upperNode, BodyNode lowerNode, BodyNode footNode)
        {
            var upper = rig!.TryGetBone(upperNode);
            var lower = rig.TryGetBone(lowerNode);
            var foot = rig.TryGetBone(footNode);
            if (upper is not { IsDestroyed: false } || lower is not { IsDestroyed: false } || foot is not { IsDestroyed: false })
                return;
            float thigh = (upper.GlobalPosition - lower.GlobalPosition).Length;
            float shin = (lower.GlobalPosition - foot.GlobalPosition).Length;
            float fitted = foot.GlobalPosition.y + thigh + shin + hips.GlobalPosition.y - upper.GlobalPosition.y;
            if (!float.IsFinite(fitted) || thigh <= 1e-5f || shin <= 1e-5f)
                return;
            height += fitted;
            legs++;
        }
    }

    public static LocalViewOverride? EnsureHeadViewOverride(Slot avatarRoot, HumanoidRig rig)
    {
        var head = rig?.TryGetBone(BodyNode.Head);
        if (head == null || head.IsDestroyed)
            return null;
        if (HeadHide(avatarRoot, head) is { } existing)
            return existing;

        var view = head.AttachComponent<LocalViewOverride>();
        view.HideFromOwnView();
        view.ListBoundRenderers();
        return view;
    }

    // writes the head-rigged meshes into the head hide, for a hide added before its meshes or models added after.
    // returns how many
    public static int ListHeadMeshes(Slot avatarRoot)
    {
        var rig = OwnParts.Component<HumanoidRig>(avatarRoot);
        var head = rig?.TryGetBone(BodyNode.Head);
        if (head == null || head.IsDestroyed)
            return 0;
        return HeadHide(avatarRoot!, head)?.ListBoundRenderers() ?? 0;
    }

    private static LocalViewOverride? HeadHide(Slot avatarRoot, Slot head)
    {
        for (var walk = head; walk != null; walk = walk.Parent)
        {
            foreach (var existing in walk.GetComponents<LocalViewOverride>())
            {
                if (!existing.IsDestroyed && existing.HidesFromOwnView)
                    return existing;
            }
            if (walk == avatarRoot)
                break;
        }
        return null;
    }

    public static Slot AutoPlaceReferences(Slot avatarRoot, HumanoidRig rig, bool feet, bool pelvis)
    {
        if (avatarRoot == null || rig == null)
            return null!;

        var existing = avatarRoot.FindChild("AvatarReferences", recursive: false);
        if (existing != null && !existing.IsDestroyed)
            existing.Destroy();

        var root = avatarRoot.AddSlot("AvatarReferences");
        root.LocalPosition.Value = float3.Zero;
        root.LocalRotation.Value = floatQ.Identity;

        var view = ComputeViewFromHeadProxy(avatarRoot, rig);
        if (!view.Valid)
            view = ComputeView(avatarRoot, rig);
        Place(root, AvatarReferenceKind.View, "View", view);
        var leftGrip = ComputeHandGrip(avatarRoot, rig, rightSide: false);
        var rightGrip = ComputeHandGrip(avatarRoot, rig, rightSide: true);
        Place(root, AvatarReferenceKind.LeftHandGrip, "LeftHandGrip", leftGrip);
        Place(root, AvatarReferenceKind.RightHandGrip, "RightHandGrip", rightGrip);

        Place(root, AvatarReferenceKind.LeftHandToolAnchor, "LeftHandToolAnchor", ComputeToolAnchor(avatarRoot, rig, false, leftGrip));
        Place(root, AvatarReferenceKind.RightHandToolAnchor, "RightHandToolAnchor", ComputeToolAnchor(avatarRoot, rig, true, rightGrip));
        Place(root, AvatarReferenceKind.LeftHandGrabAnchor, "LeftHandGrabAnchor", ComputeGrabAnchor(avatarRoot, rig, false, leftGrip));
        Place(root, AvatarReferenceKind.RightHandGrabAnchor, "RightHandGrabAnchor", ComputeGrabAnchor(avatarRoot, rig, true, rightGrip));

        if (feet)
        {
            Place(root, AvatarReferenceKind.LeftFoot, "LeftFoot", ComputeFoot(avatarRoot, rig, rightSide: false));
            Place(root, AvatarReferenceKind.RightFoot, "RightFoot", ComputeFoot(avatarRoot, rig, rightSide: true));
        }
        if (pelvis)
            Place(root, AvatarReferenceKind.Pelvis, "Pelvis", ComputePelvis(avatarRoot, rig));

        return root;
    }

    private static void Place(Slot referenceRoot, AvatarReferenceKind kind, string name, in RefPose pose)
    {
        if (!pose.Valid)
            return;
        // referenceRoot is identity under the avatar, so avatar-local == here
        var slot = referenceRoot.AddSlot(name);
        slot.LocalPosition.Value = pose.LocalPosition;
        slot.LocalRotation.Value = pose.LocalRotation;
        slot.AttachComponent<AvatarReferencePoint>().Kind.Value = kind;
    }

    // slides along the pose's OWN axes, rotation kept. both avatar-local so it drops straight into the same reference subtree
    private static RefPose OffsetInPose(in RefPose pose, in float3 localOffset)
    {
        if (!pose.Valid)
            return default;
        return new RefPose
        {
            Valid = true,
            LocalPosition = pose.LocalPosition + pose.LocalRotation * localOffset,
            LocalRotation = pose.LocalRotation,
        };
    }

    private static RefPose ToLocal(Slot avatarRoot, in float3 worldPos, in floatQ worldRot)
        => new RefPose
        {
            Valid = true,
            LocalPosition = avatarRoot.GlobalPointToLocal(worldPos),
            LocalRotation = avatarRoot.GlobalRotation.Inverse * worldRot,
        };

    private static Slot? FirstBone(HumanoidRig rig, BodyNode[] nodes)
    {
        foreach (var node in nodes)
        {
            var bone = rig.TryGetBone(node);
            if (bone != null && !bone.IsDestroyed)
                return bone;
        }
        return null;
    }

    private static float3 Flatten(float3 v)
    {
        v.y = 0f;
        return v.LengthSquared > 1e-6f ? v.Normalized : float3.Backward;
    }

    // axis must be unit length
    private static float3 Reject(float3 v, float3 axis)
        => v - axis * float3.Dot(v, axis);

    // facing axis is Backward, IK/slot convention. two swings because floatQ.LookRotation returns the fucking INVERSE
    private static floatQ BuildRotation(float3 forward, float3 up)
    {
        if (forward.LengthSquared < 1e-8f)
            return floatQ.Identity;
        forward = forward.Normalized;

        floatQ q1 = FabrikSolver.FromToRotation(float3.Backward, forward);
        float3 curUp = q1 * float3.Up;
        float3 upProj = up - forward * float3.Dot(up, forward);
        if (upProj.LengthSquared < 1e-6f)
            return q1;
        floatQ q2 = FabrikSolver.FromToRotation(curUp, upProj.Normalized);
        return q2 * q1;
    }
}
