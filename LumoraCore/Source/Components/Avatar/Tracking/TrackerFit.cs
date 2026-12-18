// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Lumora.Core.Components.Avatar.IK;
using Lumora.Core.Input;
using Lumora.Core.Math;

namespace Lumora.Core.Components.Avatar;

// calibration origin is the eye position projected onto the user-root floor, with the body facing +Z in user-root units
// preserve the same transforms in live-slot calibration and numeric refitting - xlinka
public static class TrackerFit
{
    public struct Joint
    {
        public BodyNode Node;
        public float3 Position;
        public floatQ Rotation;
    }

    // four-legged bodies solve elsewhere and no tracker socket feeds them
    public static HumanoidRig? HumanoidOf(Slot? avatar)
    {
        if (avatar == null || avatar.IsDestroyed)
            return null;
        if (OwnParts.Component<QuadrupedIK>(avatar) is { IsDestroyed: false }
            || OwnParts.Component<QuadrupedRig>(avatar) is { IsDestroyed: false, IsQuadruped: true })
            return null;
        var rig = OwnParts.Component<HumanoidRig>(avatar);
        return rig is { IsDestroyed: false } && rig.Bones.Count > 0 ? rig : null;
    }

    public static void ToFrame(float3 origin, floatQ turn, float3 position, floatQ rotation, out float3 framePosition, out floatQ frameRotation)
    {
        floatQ inverse = turn.Inverse;
        framePosition = inverse * (position - origin);
        frameRotation = (inverse * rotation.Normalized).Normalized;
    }

    public static float3 FromFrame(float3 origin, floatQ turn, float3 framePosition) => origin + turn * framePosition;

    // knees and elbows only steer the bend, nothing reads their bone turn. they get turned to face the way the joint
    // points in the T-pose instead, knee ahead and elbow behind, so the IK can hold the plane off the trackers facing
    // when the limb straightens and the joint sits on its line
    public static bool Steers(BodyNode node)
        => node is BodyNode.LeftLowerLeg or BodyNode.RightLowerLeg or BodyNode.LeftLowerArm or BodyNode.RightLowerArm;

    // in the frame, ahead for a knee and behind for an elbow
    public static float3 Facing(BodyNode node)
        => node is BodyNode.LeftLowerArm or BodyNode.RightLowerArm ? float3.Backward : float3.Forward;

    // a turn that takes +Z onto the direction, yaw then pitch so straight back is as fine as straight ahead
    public static floatQ Aim(float3 direction)
    {
        if (direction.LengthSquared < 1e-10f)
            return floatQ.Identity;
        direction = direction.Normalized;
        float yaw = MathF.Atan2(direction.x, direction.z);
        float pitch = -MathF.Asin(System.Math.Clamp(direction.y, -1f, 1f));
        return (floatQ.AxisAngleRad(float3.Up, yaw) * floatQ.AxisAngleRad(float3.Right, pitch)).Normalized;
    }

    // child transform under the trackers slot, positioner applies it as the body node slots local pose
    public static void Offsets(in Joint joint, float3 trackerPosition, floatQ trackerRotation, out float3 positionOffset, out floatQ rotationOffset)
        => Offsets(joint, trackerPosition, trackerRotation, Facing(joint.Node), out positionOffset, out rotationOffset);

    // facing is frame space and only read for knees and elbows
    public static void Offsets(in Joint joint, float3 trackerPosition, floatQ trackerRotation, float3 facing,
        out float3 positionOffset, out floatQ rotationOffset)
    {
        floatQ inverse = trackerRotation.Normalized.Inverse;
        positionOffset = inverse * (joint.Position - trackerPosition);
        rotationOffset = (inverse * (Steers(joint.Node) ? Aim(facing) : joint.Rotation.Normalized)).Normalized;
    }

    // correct the stance mismatch before it gets baked into every bloody joint offset and cap the frame correction - xlinka
    public const float MostTurn = 0.61f;
    public const float MostShift = 0.1f;

    public static void Lean(List<(float3 PersonLeft, float3 PersonRight, float3 BodyLeft, float3 BodyRight)> pairs,
        float3 origin, floatQ turn, out float3 personOrigin, out floatQ personTurn)
    {
        personOrigin = origin;
        personTurn = turn;
        float weight = 0f, angle = 0f;
        for (int i = 0; i < pairs.Count; i++)
        {
            float3 person = pairs[i].PersonRight - pairs[i].PersonLeft;
            float3 body = pairs[i].BodyRight - pairs[i].BodyLeft;
            person.y = 0f;
            body.y = 0f;
            float w = MathF.Min(person.Length, body.Length);
            if (w < 0.05f)
                continue;
            float a = MathF.Atan2(person.x, person.z) - MathF.Atan2(body.x, body.z);
            while (a > MathF.PI) a -= 2f * MathF.PI;
            while (a < -MathF.PI) a += 2f * MathF.PI;
            angle += a * w;
            weight += w;
        }
        if (weight <= 0f)
            return;
        angle /= weight;
        angle = System.Math.Clamp(angle, -MostTurn, MostTurn);

        var spin = floatQ.AxisAngleRad(float3.Up, angle);
        float3 side = turn * float3.Right;
        side.y = 0f;
        side = side.LengthSquared > 1e-8f ? side.Normalized : float3.Right;
        float shift = 0f;
        for (int i = 0; i < pairs.Count; i++)
        {
            float3 body = (pairs[i].BodyLeft + pairs[i].BodyRight) * 0.5f;
            float3 person = (pairs[i].PersonLeft + pairs[i].PersonRight) * 0.5f;
            float3 swung = origin + spin * (body - origin);
            float3 bodySpan = pairs[i].BodyRight - pairs[i].BodyLeft;
            bodySpan.y = 0f;
            shift += float3.Dot(person - swung, side) * bodySpan.Length;
        }
        float spans = 0f;
        for (int i = 0; i < pairs.Count; i++)
        {
            float3 bodySpan = pairs[i].BodyRight - pairs[i].BodyLeft;
            bodySpan.y = 0f;
            spans += bodySpan.Length;
        }
        shift = spans > 1e-5f ? System.Math.Clamp(shift / spans, -MostShift, MostShift) : 0f;

        personTurn = (spin * turn).Normalized;
        personOrigin = origin + side * shift;
    }

    // the avatar as it stands now, the calibration has it in its T-pose
    public static bool Measure(Slot userRoot, HumanoidRig rig, Slot avatar, List<Joint> joints, out float3 origin, out floatQ turn)
    {
        var read = new Reader(null);
        return Collect(read, userRoot, rig, avatar, joints, out origin, out turn);
    }

    // the T-pose worked out on a copy of the bones, nothing written to the avatar
    public static bool MeasureTPose(Slot userRoot, HumanoidRig rig, Slot avatar, List<Joint> joints, out float3 origin, out floatQ turn)
    {
        joints.Clear();
        origin = float3.Zero;
        turn = floatQ.Identity;
        if (userRoot == null || userRoot.IsDestroyed || rig == null || rig.IsDestroyed || avatar == null || avatar.IsDestroyed)
            return false;

        var seeds = new List<Slot>();
        foreach (var node in rig.Bones.Keys)
        {
            if (rig.TryGetBone(node) is { IsDestroyed: false } bone && !ReferenceEquals(bone, avatar))
                seeds.Add(bone);
        }
        if (rig.Slot is { IsDestroyed: false } rigSlot)
            seeds.Add(rigSlot);
        if (seeds.Count == 0)
            return false;

        var pose = new SolvePose();
        pose.Build(seeds, avatar);
        if (!pose.Contained || !pose.Gather())
            return false;

        try
        {
            var read = new Reader(pose);
            RestoreRest(pose, rig, avatar);
            MakeTPose(read, pose, rig, Facing(read, rig, avatar));
            return Collect(read, userRoot, rig, avatar, joints, out origin, out turn);
        }
        catch (InvalidOperationException)
        {
            joints.Clear();
            return false;
        }
    }

    private static bool Collect(Reader read, Slot userRoot, HumanoidRig rig, Slot avatar, List<Joint> joints, out float3 origin, out floatQ turn)
    {
        joints.Clear();
        origin = float3.Zero;
        turn = floatQ.Identity;
        if (userRoot == null || userRoot.IsDestroyed)
            return false;

        var headBone = Bone(rig, BodyNode.Head);
        float3 head = userRoot.GlobalPointToLocal(headBone != null ? read.P(headBone) + read.R(headBone) * EyeOffset(avatar, headBone) : read.P(avatar));
        float3 facing = userRoot.GlobalRotation.Inverse * Facing(read, rig, avatar);
        facing.y = 0f;
        float yaw = facing.LengthSquared > 1e-8f ? MathF.Atan2(facing.x, facing.z) : MathF.PI;
        origin = new float3(head.x, 0f, head.z);
        turn = floatQ.AxisAngleRad(float3.Up, yaw);

        foreach (var node in TrackerRoles.Mappable)
        {
            var bone = BoneOf(rig, node);
            if (bone == null)
                continue;
            ToFrame(origin, turn, userRoot.GlobalPointToLocal(read.P(bone)), userRoot.GlobalRotationToLocal(read.R(bone)),
                out var position, out var rotation);
            joints.Add(new Joint
            {
                Node = node,
                Position = position,
                Rotation = rotation,
            });
        }
        return joints.Count > 0;
    }

    private static Slot? Bone(HumanoidRig rig, BodyNode node)
        => rig.TryGetBone(node) is { IsDestroyed: false } bone ? bone : null;

    // the bone a tracker on that place drives. plenty of bodies have no chest bone, a chest tracker goes on the upper
    // chest then, else the spine. calibration, the refit and the solver all ask here so they agree on the bone - xlinka
    public static Slot? BoneOf(HumanoidRig? rig, BodyNode node)
    {
        if (rig == null || rig.IsDestroyed)
            return null;
        if (node != BodyNode.Chest)
            return Bone(rig, node);
        return Bone(rig, BodyNode.Chest) ?? Bone(rig, BodyNode.UpperChest) ?? Bone(rig, BodyNode.Spine);
    }

    // worn, the IK puts the eyes on the view and the head bone behind them, so the frame hangs off the eyes too. the
    // eyes ride the head bone, read off it as it is now they carry onto the posed copy
    private static float3 EyeOffset(Slot avatar, Slot head)
    {
        if (avatar.GetComponent<AvatarIK>() is { IsDestroyed: false } ik && ik.TryGetEyePoint(out var eye))
            return head.GlobalRotation.Inverse * (eye - head.GlobalPosition);
        return float3.Zero;
    }

    // where calibration stands the frozen body, the point that goes under the headset
    public static float3 EyePoint(Slot avatar, Slot head)
        => avatar.GetComponent<AvatarIK>() is { IsDestroyed: false } ik && ik.TryGetEyePoint(out var eye) ? eye : head.GlobalPosition;

    private sealed class Reader
    {
        private readonly SolvePose? _pose;

        public Reader(SolvePose? pose) => _pose = pose;

        public float3 P(Slot slot) => _pose != null ? _pose.Position(slot) : slot.GlobalPosition;

        public floatQ R(Slot slot) => _pose != null ? _pose.Rotation(slot) : slot.GlobalRotation;

        public float3 Dir(Slot slot, float3 local) => _pose != null ? _pose.DirectionToGlobal(slot, local) : slot.LocalDirectionToGlobal(local);
    }

    // ---- the calibration T-pose on a copy, same as TrackerCalibration.LockAvatar does on the slots ----

    // the rest the calibration stands the body in, slot-local. the IK's stored rest first, then a skeleton rest only
    // where it was taken against the bone's own parent. a skinned mesh keeps its rests against the nearest bone it
    // binds or its own space, read as local that throws hips or a head metres off the body - xlinka
    public static void RestLocals(Slot avatar, HumanoidRig rig, List<(Slot Bone, float3 Position, floatQ Rotation)> into)
    {
        into.Clear();
        if (avatar == null || avatar.IsDestroyed || rig == null || rig.IsDestroyed)
            return;

        var rigBones = new HashSet<Slot>();
        foreach (var node in rig.Bones.Keys)
        {
            if (Bone(rig, node) is { } bone && !ReferenceEquals(bone, avatar))
                rigBones.Add(bone);
        }

        var taken = new HashSet<Slot>();
        if (OwnParts.Component<AvatarIK>(avatar) is { IsDestroyed: false } ik)
        {
            ik.RestLocalPose(rig, into);
            for (int i = into.Count - 1; i >= 0; i--)
            {
                if (!rigBones.Contains(into[i].Bone) || !taken.Add(into[i].Bone))
                    into.RemoveAt(i);
            }
        }

        foreach (var skeleton in OwnParts.Components<SkeletonBuilder>(avatar))
        {
            if (skeleton.IsDestroyed)
                continue;
            int count = System.Math.Min(skeleton.BoneSlots.Count, System.Math.Min(skeleton.RestPoseTransforms.Count, skeleton.RestPoseParents.Count));
            for (int i = 0; i < count; i++)
            {
                var bone = skeleton.BoneSlots[i];
                if (bone == null || bone.IsDestroyed || !rigBones.Contains(bone) || taken.Contains(bone))
                    continue;
                int parent = skeleton.RestPoseParents[i];
                if (parent < 0 || parent >= skeleton.BoneSlots.Count || !ReferenceEquals(skeleton.BoneSlots[parent], bone.Parent))
                    continue;
                if (!TryDecompose(skeleton.RestPoseTransforms[i], out var position, out var rotation))
                    continue;
                taken.Add(bone);
                into.Add((bone, position, rotation));
            }
        }
    }

    private static void RestoreRest(SolvePose pose, HumanoidRig rig, Slot avatar)
    {
        var rest = new List<(Slot Bone, float3 Position, floatQ Rotation)>();
        RestLocals(avatar, rig, rest);
        foreach (var (bone, position, rotation) in rest)
        {
            if (bone.LocalPosition.IsDriven || bone.LocalRotation.IsDriven)
                continue;
            pose.SetLocalPosition(bone, position);
            pose.SetLocalRotation(bone, rotation);
        }
    }

    private static void MakeTPose(Reader read, SolvePose pose, HumanoidRig rig, float3 fwd)
    {
        fwd.y = 0f;
        fwd = fwd.LengthSquared > 1e-6f ? fwd.Normalized : float3.Backward;

        float3 right = float3.Cross(fwd, float3.Up);
        right = right.LengthSquared > 1e-6f ? right.Normalized : float3.Right;
        float3 left = -right;
        float3 down = new float3(0f, -1f, 0f);

        Align(read, pose, rig, BodyNode.LeftUpperArm, BodyNode.LeftLowerArm, left);
        Align(read, pose, rig, BodyNode.LeftLowerArm, BodyNode.LeftHand, left);
        Align(read, pose, rig, BodyNode.RightUpperArm, BodyNode.RightLowerArm, right);
        Align(read, pose, rig, BodyNode.RightLowerArm, BodyNode.RightHand, right);
        Align(read, pose, rig, BodyNode.LeftUpperLeg, BodyNode.LeftLowerLeg, down);
        Align(read, pose, rig, BodyNode.LeftLowerLeg, BodyNode.LeftFoot, down);
        Align(read, pose, rig, BodyNode.RightUpperLeg, BodyNode.RightLowerLeg, down);
        Align(read, pose, rig, BodyNode.RightLowerLeg, BodyNode.RightFoot, down);
    }

    private static void Align(Reader read, SolvePose pose, HumanoidRig rig, BodyNode parent, BodyNode child, float3 direction)
    {
        var p = Bone(rig, parent);
        var c = Bone(rig, child);
        if (p == null || c == null)
            return;

        float3 current = read.P(c) - read.P(p);
        if (current.LengthSquared < 1e-8f)
            return;
        floatQ delta = FromTo(current.Normalized, direction.Normalized);
        floatQ global = delta * read.R(p);
        var above = p.Parent;
        pose.SetLocalRotation(p, above != null ? read.R(above).Inverse * global : global);
    }

    private static floatQ FromTo(float3 from, float3 to)
    {
        float d = float3.Dot(from, to);
        if (d >= 0.99999f)
            return floatQ.Identity;
        if (d <= -0.99999f)
        {
            float3 axis = float3.Cross(float3.Up, from);
            if (axis.LengthSquared < 1e-6f)
                axis = float3.Cross(float3.Right, from);
            return floatQ.AxisAngle(axis.Normalized, MathF.PI);
        }
        float3 c = float3.Cross(from, to).Normalized;
        float angle = (float)System.Math.Acos(System.Math.Clamp(d, -1f, 1f));
        return floatQ.AxisAngleRad(c, angle);
    }

    // ---- facing, as AvatarCalibration.TryComputeBodyAxes and HumanoidRig.GuessForwardAxis read it ----

    private static float3 Facing(Reader read, HumanoidRig rig, Slot avatar)
    {
        float3 forward;
        var head = Bone(rig, BodyNode.Head);
        if (head == null)
        {
            forward = read.R(avatar) * float3.Backward;
        }
        else
        {
            float3 up = float3.Up;
            if (Bone(rig, BodyNode.Hips) is { } hips)
            {
                float3 u = read.P(head) - read.P(hips);
                if (u.LengthSquared > 1e-6f)
                    up = u.Normalized;
            }

            if (GuessForward(read, rig) is { } guess && guess.LengthSquared > 1e-6f)
            {
                forward = guess;
            }
            else if (Bone(rig, BodyNode.LeftUpperArm) is { } leftUpper && Bone(rig, BodyNode.RightUpperArm) is { } rightUpper)
            {
                float3 line = read.P(rightUpper) - read.P(leftUpper);
                float3 right = line.LengthSquared > 1e-6f ? line.Normalized : float3.Right;
                forward = float3.Cross(up, right);
            }
            else
            {
                forward = read.R(head) * float3.Backward;
            }
            if (forward.LengthSquared < 1e-6f)
                forward = float3.Backward;
            forward = forward.Normalized;
        }

        forward.y = 0f;
        return forward.LengthSquared > 1e-6f ? forward.Normalized : float3.Backward;
    }

    private static float3? GuessForward(Reader read, HumanoidRig rig)
    {
        var hips = Bone(rig, BodyNode.Hips);
        var head = Bone(rig, BodyNode.Head);
        if (hips == null || head == null)
            return null;

        if (!RightLine(read, rig, BodyNode.LeftUpperArm, BodyNode.RightUpperArm, out float3 right)
            && !RightLine(read, rig, BodyNode.LeftShoulder, BodyNode.RightShoulder, out right)
            && !RightLine(read, rig, BodyNode.LeftHand, BodyNode.RightHand, out right))
            return null;

        float3 up = read.P(head) - read.P(hips);
        if (up.LengthSquared < 1e-8f)
            up = float3.Up;
        up = up.Normalized;

        float3 forward = float3.Cross(up, right);
        forward.y = 0f;
        if (forward.LengthSquared < 1e-8f)
            return null;
        forward = forward.Normalized;

        if (ToeForward(read, rig, out float3 toe) && float3.Dot(forward, toe) < 0f)
            forward = -forward;

        return SnapToRootAxis(read, rig, forward);
    }

    private static bool RightLine(Reader read, HumanoidRig rig, BodyNode left, BodyNode right, out float3 direction)
    {
        direction = float3.Right;
        var l = Bone(rig, left);
        var r = Bone(rig, right);
        if (l == null || r == null)
            return false;
        float3 line = read.P(r) - read.P(l);
        line.y = 0f;
        if (line.LengthSquared < 1e-8f)
            return false;
        direction = line.Normalized;
        return true;
    }

    private static bool ToeForward(Reader read, HumanoidRig rig, out float3 direction)
    {
        direction = float3.Zero;
        float3 sum = float3.Zero;
        Add(BodyNode.LeftFoot, BodyNode.LeftToes);
        Add(BodyNode.RightFoot, BodyNode.RightToes);
        sum.y = 0f;
        if (sum.LengthSquared < 1e-8f)
            return false;
        direction = sum.Normalized;
        return true;

        void Add(BodyNode footNode, BodyNode toeNode)
        {
            var foot = Bone(rig, footNode);
            var toe = Bone(rig, toeNode);
            if (foot == null || toe == null)
                return;
            float3 d = read.P(toe) - read.P(foot);
            d.y = 0f;
            if (d.LengthSquared > 1e-8f)
                sum += d.Normalized;
        }
    }

    private static float3 SnapToRootAxis(Reader read, HumanoidRig rig, float3 forward)
    {
        var slot = rig.Slot;
        if (slot == null || slot.IsDestroyed || forward.LengthSquared < 1e-8f)
            return forward;

        float3 best = forward;
        float bestDot = -1f;
        Try(float3.Forward);
        Try(float3.Backward);
        Try(float3.Left);
        Try(float3.Right);
        return bestDot > 0.9848f ? best : forward;

        void Try(float3 local)
        {
            float3 axis = read.Dir(slot, local);
            axis.y = 0f;
            if (axis.LengthSquared < 1e-8f)
                return;
            axis = axis.Normalized;
            float dot = float3.Dot(axis, forward);
            if (dot > bestDot)
            {
                bestDot = dot;
                best = axis;
            }
        }
    }

    public static bool TryDecompose(in float4x4 m, out float3 position, out floatQ rotation)
    {
        position = new float3(m[0, 3], m[1, 3], m[2, 3]);
        rotation = floatQ.Identity;

        var x = new float3(m[0, 0], m[1, 0], m[2, 0]);
        var y = new float3(m[0, 1], m[1, 1], m[2, 1]);
        var z = new float3(m[0, 2], m[1, 2], m[2, 2]);
        if (x.LengthSquared < 1e-12f || y.LengthSquared < 1e-12f || z.LengthSquared < 1e-12f)
            return false;
        x = x.Normalized;
        y = y.Normalized;
        z = z.Normalized;
        if (float3.Dot(float3.Cross(x, y), z) < 0f)
            return false;

        float m00 = x.x, m10 = x.y, m20 = x.z;
        float m01 = y.x, m11 = y.y, m21 = y.z;
        float m02 = z.x, m12 = z.y, m22 = z.z;

        float trace = m00 + m11 + m22;
        float qx, qy, qz, qw;
        if (trace > 0f)
        {
            float s = MathF.Sqrt(trace + 1f) * 2f;
            qw = 0.25f * s;
            qx = (m21 - m12) / s;
            qy = (m02 - m20) / s;
            qz = (m10 - m01) / s;
        }
        else if (m00 > m11 && m00 > m22)
        {
            float s = MathF.Sqrt(1f + m00 - m11 - m22) * 2f;
            qw = (m21 - m12) / s;
            qx = 0.25f * s;
            qy = (m01 + m10) / s;
            qz = (m02 + m20) / s;
        }
        else if (m11 > m22)
        {
            float s = MathF.Sqrt(1f + m11 - m00 - m22) * 2f;
            qw = (m02 - m20) / s;
            qx = (m01 + m10) / s;
            qy = 0.25f * s;
            qz = (m12 + m21) / s;
        }
        else
        {
            float s = MathF.Sqrt(1f + m22 - m00 - m11) * 2f;
            qw = (m10 - m01) / s;
            qx = (m02 + m20) / s;
            qy = (m12 + m21) / s;
            qz = 0.25f * s;
        }

        var q = new floatQ(qx, qy, qz, qw);
        if (float.IsNaN(q.Length) || q.Length < 1e-6f)
            return false;
        q = q.Normalized;

        var rebuilt = float4x4.Rotate(q);
        float worst = 0f;
        worst = MathF.Max(worst, MathF.Abs(rebuilt[0, 0] - m00));
        worst = MathF.Max(worst, MathF.Abs(rebuilt[1, 0] - m10));
        worst = MathF.Max(worst, MathF.Abs(rebuilt[2, 0] - m20));
        worst = MathF.Max(worst, MathF.Abs(rebuilt[0, 1] - m01));
        worst = MathF.Max(worst, MathF.Abs(rebuilt[1, 1] - m11));
        worst = MathF.Max(worst, MathF.Abs(rebuilt[2, 1] - m21));
        worst = MathF.Max(worst, MathF.Abs(rebuilt[0, 2] - m02));
        worst = MathF.Max(worst, MathF.Abs(rebuilt[1, 2] - m12));
        worst = MathF.Max(worst, MathF.Abs(rebuilt[2, 2] - m22));
        if (worst > 1e-3f)
            return false;

        rotation = q;
        return true;
    }
}
