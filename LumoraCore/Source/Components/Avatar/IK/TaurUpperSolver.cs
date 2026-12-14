// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Lumora.Core.Input;
using Lumora.Core.Math;

namespace Lumora.Core.Components.Avatar.IK;

// Runs after the quadruped solver positions the junction. Only upper-body rotations change; rig lengths stay fixed.
public sealed class TaurUpperSolver
{
    public struct Target
    {
        public bool Valid;
        public float3 Position;
        public floatQ Rotation;
        public float Weight;
    }

    private struct Arm
    {
        public bool Valid;
        public Slot? Shoulder;
        public Slot Upper, Lower, Hand;
        public Slot Parent;
        public float Side;
        public float UpperLength, LowerLength;
        // the bind already hangs at the side so thats the idle, a T or wide A bind gets a natural hang instead
        public bool Hangs;
    }

    // radians per joint, forward bend toward the body's front
    public float SpineForwardBend = 0.55f;
    public float SpineBackBend = 0.22f;
    public float SpineSideBend = 0.35f;
    // share of the heads turn off the body the torso takes, and the most it takes
    public float TorsoTwistShare = 0.45f;
    public float MaxTorsoTwist = 0.7f;
    public float ShoulderShare = 0.3f;
    public float MaxShoulderSwing = 0.45f;
    public int Iterations = 12;

    private Slot? _junction;
    private readonly List<Slot> _chain = new();
    private float[] _lengths = Array.Empty<float>();
    private float3[] _joints = Array.Empty<float3>();
    private float3[] _rest = Array.Empty<float3>();
    private FabrikSolver.JointLimit[] _limits = Array.Empty<FabrikSolver.JointLimit>();
    private Arm _left, _right;

    private readonly List<Slot> _bones = new();
    private readonly Dictionary<Slot, (float3 Position, floatQ Rotation)> _bind = new();
    private readonly Dictionary<Slot, floatQ> _restRot = new();
    private floatQ _restJunctionRot = floatQ.Identity;
    private float3 _restBodyForward = float3.Backward;
    private bool _ready;

    public bool IsReady => _ready && _junction is { IsDestroyed: false };
    public IReadOnlyList<Slot> Bones => _bones;
    public Slot? Head => _chain.Count > 0 ? _chain[^1] : null;
    public Slot? Junction => _junction;
    public int ChainCount => _chain.Count;
    public float3 RestHeadPosition { get; private set; }
    public float3 RestJunctionPosition { get; private set; }
    public float ChainReach { get; private set; }
    public float ArmReach(bool left) => left ? _left.UpperLength + _left.LowerLength : _right.UpperLength + _right.LowerLength;

    // bones the taurs humanoid half writes, for drive release before anything is captured
    public static void FindBones(HumanoidRig rig, Slot junction, List<Slot> into)
    {
        into.Clear();
        if (rig == null || junction == null)
            return;
        var head = rig.TryGetBone(BodyNode.Head);
        if (head != null && head.IsDescendantOf(junction))
        {
            int start = into.Count;
            for (var s = head; s != null && s != junction; s = s.Parent)
                into.Add(s);
            into.Reverse(start, into.Count - start);
        }
        foreach (bool left in new[] { true, false })
        {
            var arm = FindArm(rig, junction, left);
            if (!arm.Valid)
                continue;
            if (arm.Shoulder != null && !into.Contains(arm.Shoulder))
                into.Add(arm.Shoulder);
            foreach (var b in new[] { arm.Upper, arm.Lower, arm.Hand })
                if (!into.Contains(b))
                    into.Add(b);
        }
    }

    private static Arm FindArm(HumanoidRig rig, Slot junction, bool left)
    {
        var arm = new Arm { Side = left ? -1f : 1f };
        var upper = rig.TryGetBone(left ? BodyNode.LeftUpperArm : BodyNode.RightUpperArm);
        var lower = rig.TryGetBone(left ? BodyNode.LeftLowerArm : BodyNode.RightLowerArm);
        var hand = rig.TryGetBone(left ? BodyNode.LeftHand : BodyNode.RightHand);
        if (upper == null || lower == null || hand == null || !upper.IsDescendantOf(junction)
            || !lower.IsDescendantOf(upper) || !hand.IsDescendantOf(lower))
            return arm;
        var shoulder = rig.TryGetBone(left ? BodyNode.LeftShoulder : BodyNode.RightShoulder);
        if (shoulder != null && (!upper.IsDescendantOf(shoulder) || !shoulder.IsDescendantOf(junction)))
            shoulder = null;
        arm.Shoulder = shoulder;
        arm.Upper = upper;
        arm.Lower = lower;
        arm.Hand = hand;
        arm.Parent = (shoulder ?? upper).Parent;
        arm.Valid = arm.Parent != null;
        return arm;
    }

    // bones are taken in the pose they hold now as rest
    public bool Initialize(HumanoidRig rig, Slot junction)
    {
        _ready = false;
        _junction = junction;
        _chain.Clear();
        _bones.Clear();
        _bind.Clear();
        if (rig == null || rig.IsDestroyed || junction == null || junction.IsDestroyed)
            return false;

        var head = rig.TryGetBone(BodyNode.Head);
        if (head == null || !head.IsDescendantOf(junction))
            return false;
        var path = new List<Slot>();
        for (var s = head; s != null && s != junction; s = s.Parent)
            path.Add(s);
        path.Reverse();
        // a bone sitting on its parent gives no direction to solve, it rides along
        foreach (var bone in path)
        {
            if (_chain.Count > 0 && bone != head
                && float3.Distance(bone.GlobalPosition, _chain[^1].GlobalPosition) < 1e-4f)
                continue;
            _chain.Add(bone);
        }
        if (_chain.Count < 2)
            return false;

        _lengths = new float[_chain.Count - 1];
        _joints = new float3[_chain.Count];
        _rest = new float3[_chain.Count];
        _limits = new FabrikSolver.JointLimit[_chain.Count - 1];
        for (int i = 0; i < _limits.Length; i++)
        {
            // the base bends least, the neck most
            float t = _limits.Length > 1 ? (float)i / (_limits.Length - 1) : 0f;
            float give = 0.8f + 0.4f * t;
            _limits[i] = new FabrikSolver.JointLimit(SpineForwardBend * give, SpineBackBend * give, SpineSideBend * give);
        }

        _left = FindArm(rig, junction, left: true);
        _right = FindArm(rig, junction, left: false);

        foreach (var b in path)
            AddBone(b);
        foreach (var arm in new[] { _left, _right })
        {
            if (!arm.Valid)
                continue;
            if (arm.Shoulder != null)
                AddBone(arm.Shoulder);
            AddBone(arm.Upper);
            AddBone(arm.Lower);
            AddBone(arm.Hand);
        }

        _ready = true;
        ReadRest(float3.Backward);
        _left.Hangs = _left.Valid && BindHangs(_left);
        _right.Hangs = _right.Valid && BindHangs(_right);
        return true;
    }

    private void AddBone(Slot bone)
    {
        if (bone == null || _bind.ContainsKey(bone))
            return;
        _bones.Add(bone);
        _bind[bone] = (bone.LocalPosition.Value, bone.LocalRotation.Value);
    }

    // within 35 degrees of straight down and most of its reach out
    private bool BindHangs(in Arm arm)
    {
        float3 reach = arm.Hand.GlobalPosition - arm.Upper.GlobalPosition;
        float full = arm.UpperLength + arm.LowerLength;
        if (full < 1e-5f || reach.LengthSquared < 1e-10f)
            return false;
        return float3.Dot(reach.Normalized, float3.Down) > 0.82f && reach.Length > full * 0.7f;
    }

    public void ResetToDefaultPose()
    {
        foreach (var bone in _bones)
        {
            if (bone == null || bone.IsDestroyed || !_bind.TryGetValue(bone, out var bind))
                continue;
            if (!bone.LocalPosition.IsDriven)
                bone.LocalPosition.SetValueSilently(bind.Position, change: true);
            if (!bone.LocalRotation.IsDriven)
                bone.LocalRotation.SetValueSilently(bind.Rotation, change: true);
        }
    }

    // after the four-legged reset before its solve, the junction is still at rest so this is the rest frame
    public void BeginFrame(float3 restBodyForward)
    {
        if (!IsReady)
            return;
        ResetToDefaultPose();
        ReadRest(restBodyForward);
    }

    private void ReadRest(float3 restBodyForward)
    {
        _restBodyForward = Flat(restBodyForward, float3.Backward);
        _restJunctionRot = _junction!.GlobalRotation;
        RestJunctionPosition = _junction.GlobalPosition;
        _restRot.Clear();
        foreach (var bone in _bones)
            if (bone != null && !bone.IsDestroyed)
                _restRot[bone] = bone.GlobalRotation;
        ChainReach = 0f;
        for (int i = 0; i < _chain.Count; i++)
        {
            _rest[i] = _chain[i].GlobalPosition;
            if (i > 0)
            {
                _lengths[i - 1] = float3.Distance(_rest[i], _rest[i - 1]);
                ChainReach += _lengths[i - 1];
            }
        }
        RestHeadPosition = _rest[^1];
        MeasureArm(ref _left);
        MeasureArm(ref _right);
    }

    private static void MeasureArm(ref Arm arm)
    {
        if (!arm.Valid)
            return;
        arm.UpperLength = float3.Distance(arm.Upper.GlobalPosition, arm.Lower.GlobalPosition);
        arm.LowerLength = float3.Distance(arm.Lower.GlobalPosition, arm.Hand.GlobalPosition);
    }

    public void Solve(in Target head, in Target leftHand, in Target rightHand, float3 bodyForward)
    {
        if (!IsReady)
            return;
        float3 forward = Flat(bodyForward, _restBodyForward);
        float3 right = float3.Cross(forward, float3.Up).Normalized;

        // the lower body may pitch and roll under the upper half, the torso only takes its yaw
        floatQ junctionTurn = (_junction!.GlobalRotation * _restJunctionRot.Inverse).Normalized;
        FabrikSolver.DecomposeSwingTwist(junctionTurn, float3.Up, out _, out floatQ yaw);

        int n = _chain.Count;
        float3 root = _chain[0].GlobalPosition;
        // a dead straight seed never folds, a goal on its own line pulls every joint along that line. a hair of
        // forward bow gives the solve a side to bend to and its the side a back bends to anyway -xlinka
        for (int i = 0; i < n; i++)
        {
            float bow = n > 2 ? MathF.Sin(MathF.PI * i / (n - 1)) * ChainReach * 0.02f : 0f;
            _joints[i] = root + yaw * (_rest[i] - _rest[0]) + forward * bow;
        }
        float3 baseAxis = (yaw * (_rest[1] - _rest[0])).Normalized;

        float weight = head.Valid ? System.Math.Clamp(head.Weight, 0f, 1f) : 0f;
        float3 goal = float3.Lerp(_joints[n - 1], head.Valid ? head.Position : _joints[n - 1], weight);
        SolveSpine(root, goal, baseAxis, forward);

        float twist = 0f;
        if (head.Valid && weight > 1e-4f)
        {
            float3 look = Flat(head.Rotation * float3.Backward, forward);
            twist = System.Math.Clamp(SignedYaw(forward, look) * TorsoTwistShare, -MaxTorsoTwist, MaxTorsoTwist) * weight;
        }
        float twistEach = n > 1 ? twist / (n - 1) : 0f;

        for (int i = 0; i < n - 1; i++)
        {
            var bone = _chain[i];
            float3 current = _chain[i + 1].GlobalPosition - bone.GlobalPosition;
            float3 wanted = _joints[i + 1] - _joints[i];
            if (current.LengthSquared < 1e-10f || wanted.LengthSquared < 1e-10f)
                continue;
            floatQ rotation = FabrikSolver.FromToRotation(current, wanted) * bone.GlobalRotation;
            if (MathF.Abs(twistEach) > 1e-5f)
                rotation = floatQ.AxisAngle(wanted.Normalized, twistEach) * rotation;
            WriteGlobalRotation(bone, rotation.Normalized);
        }

        var headBone = _chain[n - 1];
        if (head.Valid && weight > 1e-4f && _restRot.TryGetValue(headBone, out var restHead))
        {
            floatQ aim = FabrikSolver.ViewRotationDelta(_restBodyForward, head.Rotation);
            WriteGlobalRotation(headBone, floatQ.Slerp(headBone.GlobalRotation, (aim * restHead).Normalized, weight).Normalized);
        }

        SolveArm(ref _left, leftHand, forward, right);
        SolveArm(ref _right, rightHand, forward, right);
    }

    // FABRIK with a cone on every joint, the first one measured against the rest lean of the lower back
    private void SolveSpine(float3 root, float3 goal, float3 baseAxis, float3 forward)
    {
        int n = _chain.Count;
        float total = ChainReach;
        float3 toGoal = goal - root;
        if (toGoal.Length > total * 0.999f && toGoal.LengthSquared > 1e-10f)
            goal = root + toGoal.Normalized * (total * 0.999f);
        float tolerance = MathF.Max(total * 0.0005f, 1e-5f);

        for (int iteration = 0; iteration < Iterations; iteration++)
        {
            _joints[n - 1] = goal;
            for (int i = n - 2; i >= 0; i--)
            {
                float3 d = _joints[i] - _joints[i + 1];
                _joints[i] = _joints[i + 1] + (d.LengthSquared > 1e-12f ? d.Normalized : -baseAxis) * _lengths[i];
            }
            _joints[0] = root;
            for (int i = 0; i < n - 1; i++)
            {
                float3 parent = i == 0 ? baseAxis : (_joints[i] - _joints[i - 1]).Normalized;
                float3 d = _joints[i + 1] - _joints[i];
                if (d.LengthSquared < 1e-12f)
                    d = parent;
                d = FabrikSolver.ClampToJointLimit(parent, forward, d, _limits[i]);
                _joints[i + 1] = _joints[i] + d.Normalized * _lengths[i];
            }
            if (float3.Distance(_joints[n - 1], goal) < tolerance)
                break;
        }
    }

    private void SolveArm(ref Arm arm, in Target target, float3 forward, float3 right)
    {
        if (!arm.Valid || arm.Upper.IsDestroyed || arm.Lower.IsDestroyed || arm.Hand.IsDestroyed)
            return;
        float reach = arm.UpperLength + arm.LowerLength;
        if (reach < 1e-5f)
            return;
        float weight = target.Valid ? System.Math.Clamp(target.Weight, 0f, 1f) : 0f;

        // the arm rides the torso in its rest shape here, so this is the rest hang carried by the solved spine
        float3 hand = arm.Hand.GlobalPosition;
        float3 hang = arm.Hangs
            ? hand
            : arm.Upper.GlobalPosition + (float3.Down + right * (arm.Side * 0.16f) + forward * 0.08f).Normalized * (reach * 0.94f);
        float3 goal = weight > 1e-4f ? float3.Lerp(hang, target.Position, weight) : hang;

        if (arm.Shoulder is { IsDestroyed: false } shoulder && weight > 1e-4f)
        {
            float3 from = hand - shoulder.GlobalPosition;
            float3 to = goal - shoulder.GlobalPosition;
            if (from.LengthSquared > 1e-10f && to.LengthSquared > 1e-10f)
            {
                floatQ full = FabrikSolver.FromToRotation(from, to);
                floatQ swing = floatQ.Slerp(floatQ.Identity, full, ShoulderShare * weight);
                swing = ClampAngle(swing, MaxShoulderSwing);
                WriteGlobalRotation(shoulder, (swing * shoulder.GlobalRotation).Normalized);
            }
        }

        float3 upper = arm.Upper.GlobalPosition;
        float3 elbow = arm.Lower.GlobalPosition;
        float3 wrist = arm.Hand.GlobalPosition;
        float3 line = wrist - upper;
        float3 bend = elbow - upper;
        if (line.LengthSquared > 1e-10f)
            bend -= line.Normalized * float3.Dot(bend, line.Normalized);
        float3 pole = bend.Length > reach * 0.02f && float3.Dot(bend, forward) < bend.Length * 0.5f
            ? bend
            : -forward + float3.Down * 0.4f + right * (arm.Side * 0.2f);
        FabrikSolver.SolveTwoBone(upper, upper + pole, goal, arm.UpperLength, arm.LowerLength, out float3 mid, out float3 end);

        float3 currentUpper = elbow - upper;
        float3 wantedUpper = mid - upper;
        if (currentUpper.LengthSquared > 1e-10f && wantedUpper.LengthSquared > 1e-10f)
            WriteGlobalRotation(arm.Upper, (FabrikSolver.FromToRotation(currentUpper, wantedUpper) * arm.Upper.GlobalRotation).Normalized);
        float3 currentLower = arm.Hand.GlobalPosition - arm.Lower.GlobalPosition;
        float3 wantedLower = end - mid;
        if (currentLower.LengthSquared > 1e-10f && wantedLower.LengthSquared > 1e-10f)
            WriteGlobalRotation(arm.Lower, (FabrikSolver.FromToRotation(currentLower, wantedLower) * arm.Lower.GlobalRotation).Normalized);

        if (weight > 1e-4f)
            WriteGlobalRotation(arm.Hand, floatQ.Slerp(arm.Hand.GlobalRotation, target.Rotation, weight).Normalized);
    }

    private static floatQ ClampAngle(floatQ rotation, float max)
    {
        float w = System.Math.Clamp(MathF.Abs(rotation.w), 0f, 1f);
        float angle = 2f * MathF.Acos(w);
        if (angle <= max || angle < 1e-6f)
            return rotation;
        return floatQ.Slerp(floatQ.Identity, rotation, max / angle);
    }

    private static float SignedYaw(float3 from, float3 to)
    {
        float delta = MathF.Atan2(to.x, to.z) - MathF.Atan2(from.x, from.z);
        while (delta > MathF.PI) delta -= 2f * MathF.PI;
        while (delta <= -MathF.PI) delta += 2f * MathF.PI;
        return delta;
    }

    private static float3 Flat(float3 v, float3 fallback)
    {
        v.y = 0f;
        return v.LengthSquared > 1e-8f ? v.Normalized : fallback;
    }

    private static void WriteGlobalRotation(Slot bone, in floatQ rotation)
    {
        if (bone == null || bone.IsDestroyed || bone.LocalRotation.IsDriven)
            return;
        var parent = bone.Parent;
        var local = parent != null ? parent.GlobalRotationToLocal(rotation) : rotation;
        float dot = floatQ.Dot(local, bone.LocalRotation.Value);
        if (1f - MathF.Abs(dot) > 1e-9f)
            bone.LocalRotation.SetValueSilently(local, change: true);
    }
}
