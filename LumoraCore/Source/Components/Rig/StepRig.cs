// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Lumora.Core.Math;
using Lumora.Script;

namespace Lumora.Core.Components.Rig;

[ComponentCategory("Utility/Rig")]
public class StepRig : ChainSolver
{
    // places in Bones
    public const int Pelvis = 0, Spine = 1, Chest = 2, Neck = 3, Head = 4;
    public const int LeftShoulder = 5, LeftUpperArm = 6, LeftForearm = 7, LeftHand = 8;
    public const int RightShoulder = 9, RightUpperArm = 10, RightForearm = 11, RightHand = 12;
    public const int LeftThigh = 13, LeftCalf = 14, LeftFoot = 15, LeftToes = 16;
    public const int RightThigh = 17, RightCalf = 18, RightFoot = 19, RightToes = 20;
    public const int BoneSlots = 21;

    // places in Limbs
    public const int LeftArm = 0, RightArm = 1, LeftLeg = 2, RightLeg = 3;

    // moved by the stepping, never put back to rest
    public readonly SyncRef<Slot> Root = new();

    public readonly SyncList<StepLimb> Limbs = new();

    public readonly SyncRef<Slot> HeadTarget = new();
    public readonly SyncRef<Slot> PelvisTarget = new();
    public readonly Sync<float> HeadPositionWeight = new(1f);
    public readonly Sync<float> HeadRotationWeight = new(1f);
    public readonly Sync<float> PelvisPositionWeight = new(0f);
    public readonly Sync<float> PelvisRotationWeight = new(0f);
    [Quantity(typeof(DistanceKind))]
    public readonly Sync<float> MinHeadHeight = new(0.8f);
    public readonly Sync<float> BodyPositionStiffness = new(0.55f);
    public readonly Sync<float> BodyRotationStiffness = new(0.1f);
    public readonly Sync<float> NeckStiffness = new(0.2f);
    public readonly Sync<float> KeepPelvisPosition = new(0.2f);
    [Quantity(typeof(AngleKind), "°", Stored = "deg")]
    public readonly Sync<float> MaxRootAngle = new(25f);
    [Quantity(typeof(AngleKind), "°", Stored = "deg")]
    public readonly Sync<float> RootHeadingOffset = new(0f);

    // the stepping
    public readonly Sync<float> StepWeight = new(1f);
    [Quantity(typeof(DistanceKind))]
    public readonly Sync<float> FootDistance = new(0.3f);
    [Quantity(typeof(DistanceKind))]
    public readonly Sync<float> StepThreshold = new(0.4f);
    [Quantity(typeof(AngleKind), "°", Stored = "deg")]
    public readonly Sync<float> AngleThreshold = new(60f);
    public readonly Sync<float> LeanScale = new(0.5f);
    public readonly Sync<float> MaxVelocity = new(0.4f);
    public readonly Sync<float> VelocityFactor = new(0.4f);
    public readonly Sync<float> MaxLegStretch = new(1f);
    public readonly Sync<float> RootSpeed = new(20f);
    public readonly Sync<float> StepSpeed = new(3f);
    // keys as (time, value, in slope, out slope)
    public readonly SyncList<Sync<float4>> StepHeight = new();
    public readonly SyncList<Sync<float4>> HeelHeight = new();
    [Quantity(typeof(AngleKind), "°", Stored = "deg")]
    public readonly Sync<float> RelaxTwistMinAngle = new(20f);
    public readonly Sync<float> RelaxTwistSpeed = new(400f);
    public readonly Sync<StepEase> Ease = new(StepEase.InOutSine);
    [Quantity(typeof(DistanceKind))]
    public readonly Sync<float3> CenterOffset = new(float3.Zero);

    private const float PelvisMass = 1f, HeadMass = 1f, HandMass = 0.2f;

    private readonly float3[] _foot = new float3[2];
    private readonly floatQ[] _footTurn = new floatQ[2];
    private readonly float3[] _from = new float3[2];
    private readonly float3[] _to = new float3[2];
    private readonly floatQ[] _fromTurn = new floatQ[2];
    private readonly floatQ[] _toTurn = new floatQ[2];
    private readonly floatQ[] _toRootTurn = new floatQ[2];
    private readonly floatQ[] _footToRoot = new floatQ[2];
    private readonly float[] _progress = { 1f, 1f };
    private readonly float[] _speed = { 3f, 3f };
    private readonly float[] _support = new float[2];
    private readonly float[] _supportPace = new float[2];
    private readonly float3[] _toeRead = new float3[2];
    private readonly floatQ[] _toeReadTurn = new floatQ[2];
    private readonly float3[] _thighRead = new float3[2];
    private readonly float3[] _thigh = new float3[2];
    private int _supportLeg;
    private float3 _lastCenter;
    private bool _centerSet;
    private float3 _rootVelocity;
    private floatQ _anchorFromHead = floatQ.Identity;
    private uint _seed;
    private int _steps;

    // for the proof runs
    internal int Steps => _steps;
    internal float3 PlannedFoot(int leg) => _foot[leg];
    internal bool Stepping(int leg) => _progress[leg] < 1f;

    public void SetBones(Slot?[] bones)
    {
        Bones.Clear();
        for (int i = 0; i < BoneSlots; i++)
        {
            var bone = i < bones.Length ? bones[i] : null;
            var entry = Bones.Add();
            entry.Bone.Target = bone!;
            entry.TakeRest();
        }
        while (Limbs.Count < 4)
            Limbs.Add();
    }

    private StepLimb? Limb(int index) => index < Limbs.Count ? Limbs[index] : null;

    protected override bool Ready()
    {
        if (Root.Target is not { IsDestroyed: false } || Bones.Count < BoneSlots)
            return false;
        return BoneAt(Pelvis) != null && BoneAt(Head) != null && BoneAt(LeftThigh) != null && BoneAt(LeftCalf) != null
            && BoneAt(LeftFoot) != null && BoneAt(RightThigh) != null && BoneAt(RightCalf) != null && BoneAt(RightFoot) != null;
    }

    protected override void MoreLinks(RigLinks links)
    {
        links.Write(Root.Target);
        links.WritePosition(BoneAt(Pelvis));
        links.Read(HeadTarget.Target);
        links.Read(PelvisTarget.Target);
        for (int i = 0; i < Limbs.Count; i++)
        {
            links.Read(Limbs[i]?.Target.Target);
            links.Read(Limbs[i]?.BendGoal.Target);
        }
    }

    private Slot Toe(int leg) => BoneAt(leg == 0 ? LeftToes : RightToes) ?? BoneAt(leg == 0 ? LeftFoot : RightFoot)!;

    protected override void Prime()
    {
        var root = Root.Target!;
        var head = BoneAt(Head)!;
        _anchorFromHead = (head.GlobalRotation.Inverse * root.GlobalRotation).Normalized;
        for (int leg = 0; leg < 2; leg++)
        {
            var toe = Toe(leg);
            _foot[leg] = _from[leg] = _to[leg] = toe.GlobalPosition;
            _footTurn[leg] = _fromTurn[leg] = _toTurn[leg] = toe.GlobalRotation;
            _toRootTurn[leg] = root.GlobalRotation;
            _footToRoot[leg] = (root.GlobalRotation.Inverse * toe.GlobalRotation).Normalized;
            _progress[leg] = 1f;
        }
        _seed = (uint)(ReferenceID.RawValue ^ (ReferenceID.RawValue >> 32)) | 1u;
        _centerSet = false;
        _rootVelocity = float3.Zero;
    }

    protected override void Solve(float delta)
    {
        if (GoalWeight <= 0f)
            return;
        float weight = RigMath.Clamp01(GoalWeight);
        var root = Root.Target!;
        var pelvis = BoneAt(Pelvis)!;
        var head = BoneAt(Head)!;
        float scale = MathF.Abs(root.GlobalScale.y);
        if (scale < 1e-6f)
            return;

        // the read pose, rest under where the root was left last frame
        var pelvisRead = pelvis.GlobalPosition;
        var pelvisReadTurn = pelvis.GlobalRotation;
        var headRead = head.GlobalPosition;
        var headReadTurn = head.GlobalRotation;
        var leftHand = BoneAt(LeftHand)?.GlobalPosition ?? headRead;
        var rightHand = BoneAt(RightHand)?.GlobalPosition ?? headRead;
        for (int leg = 0; leg < 2; leg++)
        {
            _toeRead[leg] = Toe(leg).GlobalPosition;
            _toeReadTurn[leg] = Toe(leg).GlobalRotation;
            _thighRead[leg] = BoneAt(leg == 0 ? LeftThigh : RightThigh)!.GlobalPosition;
        }

        // pelvis
        var pelvisPosition = pelvisRead;
        var pelvisTurn = pelvisReadTurn;
        if (PelvisTarget.Target is { IsDestroyed: false } pelvisTarget)
        {
            pelvisPosition = float3.Lerp(pelvisRead, pelvisTarget.GlobalPosition, RigMath.Clamp01(PelvisPositionWeight.Value));
            pelvisTurn = RigMath.Slerp(pelvisReadTurn, pelvisTarget.GlobalRotation, RigMath.Clamp01(PelvisRotationWeight.Value));
        }
        var pelvisShift = pelvisPosition - pelvisRead;
        for (int leg = 0; leg < 2; leg++)
            _thigh[leg] = pelvisPosition + pelvisTurn * (pelvisReadTurn.Inverse * (_thighRead[leg] - pelvisRead));

        // head, the spine bends it toward its goal. the stiffness settings are carried but the bend is one pass of
        // turns down the spine, the head lands on its goal when it can reach -xlinka
        var headGoal = headRead + pelvisShift;
        var headTurn = headReadTurn;
        if (HeadTarget.Target is { IsDestroyed: false } headTarget)
        {
            headGoal = float3.Lerp(headGoal, headTarget.GlobalPosition, RigMath.Clamp01(HeadPositionWeight.Value));
            headTurn = RigMath.Slerp(headReadTurn, headTarget.GlobalRotation, RigMath.Clamp01(HeadRotationWeight.Value));
        }

        // root turns to the heading
        var rootTurn = root.GlobalRotation;
        var rootUp = rootTurn * new float3(0f, 1f, 0f);
        var face = Face(headTurn, rootUp);
        if (MaxRootAngle.Value < 180f && face.LengthSquared > 1e-12f)
        {
            var heading = face;
            if (RootHeadingOffset.Value != 0f)
                heading = floatQ.AxisAngle(rootUp, RootHeadingOffset.Value * RigMath.Deg) * heading;
            var local = rootTurn.Inverse * heading;
            float angle = MathF.Atan2(local.x, local.z) / RigMath.Deg;
            float max = MaxRootAngle.Value, turn = 0f;
            if (angle > max)
                turn = angle - max;
            else if (angle < -max)
                turn = angle + max;
            if (turn != 0f)
                rootTurn = (floatQ.AxisAngle(rootUp, turn * RigMath.Deg) * rootTurn).Normalized;
        }

        var rootPosition = root.GlobalPosition;
        if (StepWeight.Value > 0f)
            rootPosition = Walk(root, rootPosition, rootTurn, pelvisPosition, pelvisTurn, headGoal, leftHand + pelvisShift, rightHand + pelvisShift, face, scale, delta);

        root.SetGlobalPositionSilently(float3.Lerp(root.GlobalPosition, rootPosition, weight));
        root.SetGlobalRotationSilently(RigMath.Slerp(root.GlobalRotation, rootTurn, weight));
        pelvis.SetGlobalPositionSilently(float3.Lerp(pelvis.GlobalPosition, pelvisPosition, weight));
        pelvis.SetGlobalRotationSilently(RigMath.Slerp(pelvis.GlobalRotation, pelvisTurn, weight));
        BendSpine(head, headGoal, weight);
        head.SetGlobalRotationSilently(RigMath.Slerp(head.GlobalRotation, headTurn, weight));

        for (int leg = 0; leg < 2; leg++)
            SolveLeg(leg, root, weight, scale);
    }

    // the forward the head target implies, flat on the root plane
    private float3 Face(floatQ headTurn, float3 up)
    {
        var anchor = headTurn * _anchorFromHead;
        return float3.Cross(anchor * new float3(1f, 0f, 0f), up);
    }

    private void BendSpine(Slot head, float3 goal, float weight)
    {
        float w = RigMath.Clamp01(HeadPositionWeight.Value) * weight;
        if (w <= 0f || HeadTarget.Target == null)
            return;
        int count = 0;
        for (int i = Spine; i <= Neck; i++)
            if (BoneAt(i) != null)
                count++;
        int done = 0;
        for (int i = Spine; i <= Neck; i++)
        {
            if (BoneAt(i) is not { } bone)
                continue;
            var turn = RigMath.FromTo(head.GlobalPosition - bone.GlobalPosition, goal - bone.GlobalPosition);
            Turn(bone, RigMath.Nlerp(floatQ.Identity, turn, w / (count - done)));
            done++;
        }
    }

    private float3 Walk(Slot root, float3 rootPosition, floatQ rootTurn, float3 pelvisPosition, floatQ pelvisTurn, float3 headPosition,
        float3 leftHand, float3 rightHand, float3 face, float scale, float delta)
    {
        float stepWeight = RigMath.Clamp01(StepWeight.Value);
        var rootUp = rootTurn * new float3(0f, 1f, 0f);
        float distance = FootDistance.Value * scale;
        // the left foot sits on +X of the root in this frame
        var leftOffset = new float3(distance, 0f, 0f);
        var rightOffset = new float3(-distance, 0f, 0f);

        var forward = face - rootUp * float3.Dot(face, rootUp);
        if (forward.LengthSquared < 1e-12f)
            forward = rootTurn * new float3(0f, 0f, 1f);
        var forwardTurn = RigMath.Look(forward, rootUp);
        if (RootHeadingOffset.Value != 0f)
            forwardTurn = (floatQ.AxisAngle(rootUp, RootHeadingOffset.Value * RigMath.Deg) * forwardTurn).Normalized;

        var center = (pelvisPosition * PelvisMass + headPosition * HeadMass + leftHand * HandMass + rightHand * HandMass)
            / (PelvisMass + HeadMass + 2f * HandMass);
        center += rootTurn * CenterOffset.Value;
        var velocity = delta > 0f && _centerSet ? (center - _lastCenter) / delta : float3.Zero;
        _lastCenter = center;
        _centerSet = true;
        float maxVelocity = MaxVelocity.Value * scale;
        if (velocity.Length > maxVelocity && velocity.Length > 0f)
            velocity = velocity.Normalized * maxVelocity;
        velocity *= VelocityFactor.Value;
        var centerAhead = center + velocity;

        var pelvisGround = RigMath.PointOnPlane(pelvisPosition, rootPosition, rootUp);
        var aheadGround = RigMath.PointOnPlane(centerAhead, rootPosition, rootUp);
        var pressure = float3.Lerp(_foot[0], _foot[1], 0.5f);
        float lean = RigMath.Angle(centerAhead - pressure, rootUp) * LeanScale.Value;

        for (int leg = 0; leg < 2; leg++)
        {
            var offset = leg == 0 ? leftOffset : rightOffset;
            if (_progress[leg] < 1f)
            {
                // no blocking probes here, steps are never refused
                float k = RigMath.Clamp01(delta * 10f);
                _to[leg] = float3.Lerp(_to[leg], aheadGround + rootTurn * offset, k);
                _toTurn[leg] = RigMath.Nlerp(_toTurn[leg], (forwardTurn * _footToRoot[leg]).Normalized, k);
                _toRootTurn[leg] = (_toTurn[leg] * _footToRoot[leg].Inverse).Normalized;
            }
            else
            {
                Stand(leg, forwardTurn, delta);
            }
        }

        if (CanStep())
        {
            int best = -1;
            float bestValue = float.NegativeInfinity;
            float threshold = StepThreshold.Value * scale;
            for (int leg = 0; leg < 2; leg++)
            {
                if (_progress[leg] < 1f)
                    continue;
                var offset = leg == 0 ? leftOffset : rightOffset;
                var stepTo = aheadGround + rootTurn * offset;
                float legLength = LegLength(leg);
                var thigh = _thigh[leg];
                bool lengthStep = false;
                if (float3.Distance(_foot[leg], thigh) >= legLength * MaxLegStretch.Value)
                {
                    stepTo = pelvisGround + rootTurn * offset;
                    lengthStep = true;
                }
                bool collision = false;
                int other = 1 - leg;
                if (!lengthStep)
                {
                    if (!(float3.Distance(_foot[leg], _foot[other]) < 0.25f * scale
                          && (_foot[leg] - stepTo).LengthSquared < (_foot[other] - stepTo).LengthSquared))
                        collision = LineHitsSphere(_foot[leg], stepTo, _foot[other], 0.25f * scale);
                }
                float angle = RigMath.Angle(forwardTurn, _toRootTurn[leg]);
                if (!collision || angle > AngleThreshold.Value)
                {
                    float stepDistance = float3.Distance(_foot[leg], stepTo);
                    float t = threshold + (threshold * 0.1f - threshold) * RigMath.Clamp01(lean * 0.015f);
                    if (lengthStep)
                        t *= 0.5f;
                    if (leg == 0)
                        t *= 0.9f;
                    if (stepDistance > t || angle > AngleThreshold.Value)
                    {
                        float value = -stepDistance;
                        if (value > bestValue)
                        {
                            best = leg;
                            bestValue = value;
                        }
                    }
                }
            }
            if (best >= 0)
            {
                var offset = best == 0 ? leftOffset : rightOffset;
                _speed[best] = StepSpeed.Value + StepSpeed.Value * 0.5f * Random01();
                StepTo(best, aheadGround + rootTurn * offset, forwardTurn, threshold);
            }
        }

        for (int leg = 0; leg < 2; leg++)
            Advance(leg, delta);

        // the root slides toward the middle of the planned feet
        var middle = float3.Lerp(Planted(0, rootUp), Planted(1, rootUp), 0.5f);
        middle = RigMath.PointOnPlane(middle, rootPosition, rootUp);
        var next = rootPosition + _rootVelocity * delta * 2f * stepWeight;
        next = float3.Lerp(next, middle, RigMath.Clamp01(delta * RootSpeed.Value * stepWeight));
        _rootVelocity += (middle - next) * delta * 10f;
        _rootVelocity -= rootUp * float3.Dot(_rootVelocity, rootUp);
        return next;
    }

    // the planned foot on the read toes plane
    private float3 Planted(int leg, float3 up) => RigMath.PointOnPlane(_foot[leg], _toeRead[leg], up);

    private float LegLength(int leg)
    {
        var thigh = BoneAt(leg == 0 ? LeftThigh : RightThigh)!;
        var calf = BoneAt(leg == 0 ? LeftCalf : RightCalf)!;
        var foot = BoneAt(leg == 0 ? LeftFoot : RightFoot)!;
        return float3.Distance(thigh.GlobalPosition, calf.GlobalPosition) + float3.Distance(calf.GlobalPosition, foot.GlobalPosition);
    }

    private bool CanStep()
    {
        for (int leg = 0; leg < 2; leg++)
            if (_progress[leg] < 0.8f)
                return false;
        return true;
    }

    private void StepTo(int leg, float3 point, floatQ rootTurn, float threshold)
    {
        if ((point - _to[leg]).Length < threshold && RigMath.Angle(rootTurn, _toRootTurn[leg]) < 25f)
            return;
        _from[leg] = _foot[leg];
        _to[leg] = point;
        _fromTurn[leg] = _footTurn[leg];
        _toRootTurn[leg] = rootTurn;
        _toTurn[leg] = (rootTurn * _footToRoot[leg]).Normalized;
        _progress[leg] = 0f;
        _supportLeg = 1 - leg;
        _steps++;
    }

    private void Stand(int leg, floatQ rootTurn, float delta)
    {
        float speed = RelaxTwistSpeed.Value, min = RelaxTwistMinAngle.Value;
        if (speed <= 0f || min >= 180f)
            return;
        var wanted = (rootTurn * _footToRoot[leg]).Normalized;
        float angle = RigMath.Angle(_footTurn[leg], wanted);
        if (angle > min)
            _footTurn[leg] = RigMath.RotateTowards(_footTurn[leg], wanted, MathF.Min(delta * speed * (1f - _support[leg]), angle - min));
    }

    private void Advance(int leg, float delta)
    {
        float target = leg == _supportLeg ? 1f : 0f;
        _support[leg] = SmoothDamp(_support[leg], target, ref _supportPace[leg], 0.2f, delta);
        if (_progress[leg] >= 1f)
            return;
        _progress[leg] = MathF.Min(1f, _progress[leg] + delta * _speed[leg]);
        float eased = Eased(_progress[leg], Ease.Value);
        _foot[leg] = float3.Lerp(_from[leg], _to[leg], eased);
        _footTurn[leg] = RigMath.Nlerp(_fromTurn[leg], _toTurn[leg], eased);
    }

    private void SolveLeg(int leg, Slot root, float weight, float scale)
    {
        var thigh = BoneAt(leg == 0 ? LeftThigh : RightThigh)!;
        var calf = BoneAt(leg == 0 ? LeftCalf : RightCalf)!;
        var foot = BoneAt(leg == 0 ? LeftFoot : RightFoot)!;
        var toe = Toe(leg);
        var limb = Limb(leg == 0 ? LeftLeg : RightLeg);
        var rootUp = root.GlobalRotation * new float3(0f, 1f, 0f);

        var position = toe.GlobalPosition;
        var rotation = toe.GlobalRotation;
        var footPosition = foot.GlobalPosition;
        var footTurn = foot.GlobalRotation;
        var bendNormal = float3.Cross(calf.GlobalPosition - thigh.GlobalPosition, footPosition - calf.GlobalPosition);

        float positionWeight = 0f, rotationWeight = 0f;
        if (limb?.Target.Target is { IsDestroyed: false } target)
        {
            positionWeight = RigMath.Clamp01(limb.PositionWeight.Value);
            rotationWeight = RigMath.Clamp01(limb.RotationWeight.Value);
            if (rotationWeight > 0f)
                Spin(RigMath.Nlerp(floatQ.Identity, RigMath.Between(rotation, target.GlobalRotation), rotationWeight), ref position, ref rotation, ref footPosition, ref footTurn, ref bendNormal);
            if (positionWeight > 0f)
            {
                var shift = (target.GlobalPosition - position) * positionWeight;
                position += shift;
                footPosition += shift;
            }
        }

        float stepWeight = RigMath.Clamp01(StepWeight.Value);
        if (stepWeight > 0f)
        {
            // with partial limb weights the shift is taken from the toe after the pelvis moved, not before -xlinka
            var planned = Planted(leg, rootUp) + rootUp * (Curve(StepHeight, _progress[leg]) * scale);
            var shift = (planned - position) * ((1f - positionWeight) * stepWeight);
            position += shift;
            footPosition += shift;
            var spin = RigMath.Nlerp(floatQ.Identity, RigMath.Between(rotation, _footTurn[leg]), (1f - rotationWeight) * stepWeight);
            Spin(spin, ref position, ref rotation, ref footPosition, ref footTurn, ref bendNormal);
            var heel = rootUp * (Curve(HeelHeight, _progress[leg]) * scale * stepWeight);
            var roll = RigMath.FromTo(footPosition - position, footPosition + heel - position);
            footPosition = position + roll * (footPosition - position);
            footTurn = (roll * footTurn).Normalized;
        }

        float swivel = limb?.Swivel.Value ?? 0f;
        if (limb?.BendGoal.Target is { IsDestroyed: false } bendGoal && limb.BendGoalWeight.Value > 0f)
        {
            var wanted = float3.Cross(bendGoal.GlobalPosition - thigh.GlobalPosition, position - thigh.GlobalPosition);
            var frame = RigMath.Look(bendNormal, thigh.GlobalPosition - foot.GlobalPosition);
            var relative = frame.Inverse * wanted;
            swivel += MathF.Atan2(relative.x, relative.z) / RigMath.Deg * RigMath.Clamp01(limb.BendGoalWeight.Value);
        }
        if (swivel != 0f)
        {
            var axis = thigh.GlobalPosition - toe.GlobalPosition;
            bendNormal = floatQ.AxisAngle(axis, swivel * RigMath.Deg) * bendNormal;
        }

        Triangle(thigh, calf, foot, footPosition, bendNormal, weight);
        foot.SetGlobalRotationSilently(RigMath.Slerp(foot.GlobalRotation, footTurn, weight));
    }

    // a turn of the toe target carries the foot, its turn and the bend plane round with it
    private static void Spin(floatQ by, ref float3 position, ref floatQ rotation, ref float3 footPosition, ref floatQ footTurn, ref float3 bendNormal)
    {
        footTurn = (by * footTurn).Normalized;
        rotation = (by * rotation).Normalized;
        bendNormal = by * bendNormal;
        footPosition = position + by * (footPosition - position);
    }

    private static void Triangle(Slot first, Slot second, Slot third, float3 goal, float3 bendNormal, float weight)
    {
        if (weight <= 0f)
            return;
        goal = float3.Lerp(third.GlobalPosition, goal, weight);
        var direction = goal - first.GlobalPosition;
        float square = direction.LengthSquared;
        if (square < 1e-18f)
            return;
        float length = MathF.Sqrt(square);
        float upper = (second.GlobalPosition - first.GlobalPosition).LengthSquared;
        float lower = (third.GlobalPosition - second.GlobalPosition).LengthSquared;
        var bend = float3.Cross(direction, bendNormal);
        float x = (square + upper - lower) / 2f / length;
        float y = MathF.Sqrt(MathF.Max(0f, upper - x * x));
        var toBend = RigMath.Look(direction, bend) * new float3(0f, y, x);
        var q1 = RigMath.FromTo(second.GlobalPosition - first.GlobalPosition, toBend);
        Turn(first, weight < 1f ? RigMath.Nlerp(floatQ.Identity, q1, weight) : q1);
        var q2 = RigMath.FromTo(third.GlobalPosition - second.GlobalPosition, goal - second.GlobalPosition);
        Turn(second, weight < 1f ? RigMath.Nlerp(floatQ.Identity, q2, weight) : q2);
    }

    private static bool LineHitsSphere(float3 start, float3 end, float3 center, float radius)
    {
        var line = end - start;
        var toSphere = center - start;
        float d = toSphere.Length - radius;
        if (d > line.Length)
            return false;
        var frame = RigMath.Look(line, toSphere);
        var local = frame.Inverse * toSphere;
        if (local.z < 0f)
            return d < 0f;
        return local.y - radius < 0f;
    }

    private float Random01()
    {
        _seed ^= _seed << 13;
        _seed ^= _seed >> 17;
        _seed ^= _seed << 5;
        return (_seed & 0xFFFFFF) / (float)0x1000000;
    }

    private static float SmoothDamp(float current, float target, ref float velocity, float time, float delta)
    {
        if (delta <= 0f)
            return current;
        time = MathF.Max(0.0001f, time);
        float omega = 2f / time;
        float x = omega * delta;
        float exp = 1f / (1f + x + 0.48f * x * x + 0.235f * x * x * x);
        float change = current - target;
        float temp = (velocity + omega * change) * delta;
        velocity = (velocity - omega * temp) * exp;
        float output = target + (change + temp) * exp;
        if (target - current > 0f == output > target)
        {
            output = target;
            velocity = (output - target) / delta;
        }
        return output;
    }

    internal static float Eased(float t, StepEase ease)
    {
        t = RigMath.Clamp01(t);
        switch (ease)
        {
            case StepEase.Linear: return t;
            case StepEase.InOutCubic: return t * t * (3f - 2f * t);
            case StepEase.InOutQuintic: { float s = t * t, c = s * t; return 6f * c * s - 15f * s * s + 10f * c; }
            case StepEase.InQuintic: return t * t * t * t * t;
            case StepEase.InQuartic: return t * t * t * t;
            case StepEase.InCubic: return t * t * t;
            case StepEase.InQuadratic: return t * t;
            case StepEase.InSine: return 1f - MathF.Cos(t * MathF.PI * 0.5f);
            case StepEase.OutQuintic: { float u = t - 1f; return u * u * u * u * u + 1f; }
            case StepEase.OutQuartic: { float u = t - 1f; return 1f - u * u * u * u; }
            case StepEase.OutCubic: { float u = t - 1f; return u * u * u + 1f; }
            case StepEase.OutSine: return MathF.Sin(t * MathF.PI * 0.5f);
            // the elastic and back eases are not carried, they run as the sine ease -xlinka
            default: return -0.5f * (MathF.Cos(MathF.PI * t) - 1f);
        }
    }

    // hermite through the keys, flat past the ends
    internal static float Curve(SyncList<Sync<float4>> keys, float t)
    {
        int count = keys.Count;
        if (count == 0)
            return 0f;
        var first = keys[0].Value;
        if (count == 1 || t <= first.x)
            return first.y;
        var last = keys[count - 1].Value;
        if (t >= last.x)
            return last.y;
        for (int i = 0; i < count - 1; i++)
        {
            var a = keys[i].Value;
            var b = keys[i + 1].Value;
            if (t > b.x)
                continue;
            float span = b.x - a.x;
            if (span <= 1e-9f)
                return b.y;
            float s = (t - a.x) / span;
            float s2 = s * s, s3 = s2 * s;
            return (2f * s3 - 3f * s2 + 1f) * a.y + (s3 - 2f * s2 + s) * span * a.w + (-2f * s3 + 3f * s2) * b.y + (s3 - s2) * span * b.z;
        }
        return last.y;
    }
}
