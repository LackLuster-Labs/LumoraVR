// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Math;

namespace Lumora.Core.Components.Rig;

// Bones are upper, middle, end. End rotation uses RotationWeight; the middle joint stays on the bend plane.
[ComponentCategory("Utility/Rig")]
public class LimbReach : ChainSolver
{
    public readonly Sync<float> RotationWeight = new(1f);

    // the bend plane normal in the upper bones space at rest, used until the limb has a bend of its own
    public readonly Sync<float3> BendNormal = new(new float3(1f, 0f, 0f));

    public readonly Sync<LimbBend> Bend = new(LimbBend.Current);

    public readonly SyncRef<Slot> BendGoal = new();

    public readonly Sync<float> BendWeight = new(1f);

    public readonly Sync<float> KeepRotation = new(0f);

    private float3 _bend;
    private floatQ _goalRotation = floatQ.Identity;
    private floatQ _upperFrame, _middleFrame;
    private float3 _upperNormal, _middleNormal;
    private float _upperSquare, _middleSquare;
    private floatQ _rootRest, _parentRest, _endRest;
    private bool _direct;

    protected override bool Ready() => Bones.Count >= 3 && BoneAt(0) != null && BoneAt(1) != null && BoneAt(2) != null;

    protected override void MoreLinks(RigLinks links) => links.Read(BendGoal.Target);

    protected override void Prime()
    {
        Slot upper = BoneAt(0)!, middle = BoneAt(1)!, end = BoneAt(2)!;
        _rootRest = Slot.GlobalRotation;
        if (upper.Parent != null)
            _parentRest = (_rootRest.Inverse * upper.Parent.GlobalRotation).Normalized;
        _endRest = end.GlobalRotation;
        Goal = end.GlobalPosition;
        _goalRotation = end.GlobalRotation;
        var stored = BendNormal.Value;
        _bend = stored.LengthSquared > 1e-12f ? upper.GlobalRotation * stored : new float3(1f, 0f, 0f);
        Frame(upper, middle.GlobalPosition, _bend, out _upperFrame, out _upperNormal);
        Frame(middle, end.GlobalPosition, _bend, out _middleFrame, out _middleNormal);
        var plane = float3.Cross(middle.GlobalPosition - upper.GlobalPosition, end.GlobalPosition - middle.GlobalPosition);
        if (plane.LengthSquared > 1e-14f)
            _bend = plane;
        _direct = ReferenceEquals(middle.Parent, upper) && ReferenceEquals(end.Parent, middle);
    }

    private static void Frame(Slot bone, float3 child, float3 normal, out floatQ frame, out float3 localNormal)
    {
        var look = RigMath.Look(child - bone.GlobalPosition, normal);
        frame = (bone.GlobalRotation.Inverse * look).Normalized.Inverse;
        localNormal = bone.GlobalRotation.Inverse * normal;
    }

    protected override void Solve(float delta)
    {
        Slot upper = BoneAt(0)!, middle = BoneAt(1)!, end = BoneAt(2)!;
        float weight = RigMath.Clamp01(GoalWeight);
        float rotationWeight = RigMath.Clamp01(RotationWeight.Value);
        if (Target.Target is { IsDestroyed: false } target)
        {
            Goal = target.GlobalPosition;
            _goalRotation = target.GlobalRotation;
        }

        var saved = _bend;
        if (weight > 0f)
            _bend = Modified(upper);
        float keep = RigMath.Clamp01(KeepRotation.Value) * weight;
        if (keep > 0f)
        {
            _goalRotation = RigMath.Slerp(_goalRotation, end.GlobalRotation, keep);
            rotationWeight += (1f - rotationWeight) * keep;
        }

        if (weight > 0f)
        {
            if (!_direct)
            {
                Frame(upper, middle.GlobalPosition, _bend, out _upperFrame, out _upperNormal);
                Frame(middle, end.GlobalPosition, _bend, out _middleFrame, out _middleNormal);
            }
            _upperSquare = (middle.GlobalPosition - upper.GlobalPosition).LengthSquared;
            _middleSquare = (end.GlobalPosition - middle.GlobalPosition).LengthSquared;
            var reach = float3.Lerp(end.GlobalPosition, Goal, weight);
            var normal = float3.Lerp(upper.GlobalRotation * _upperNormal, _bend, weight);
            var bendDirection = float3.Lerp(middle.GlobalPosition - upper.GlobalPosition, Direction(upper, reach, normal), weight);
            if (bendDirection.LengthSquared < 1e-18f)
                bendDirection = middle.GlobalPosition - upper.GlobalPosition;
            upper.SetGlobalRotationSilently((RigMath.Look(bendDirection, normal) * _upperFrame).Normalized);
            middle.SetGlobalRotationSilently((RigMath.Look(reach - middle.GlobalPosition, middle.GlobalRotation * _middleNormal) * _middleFrame).Normalized);
        }
        if (rotationWeight > 0f)
            end.SetGlobalRotationSilently(RigMath.Slerp(end.GlobalRotation, _goalRotation, rotationWeight));
        if (weight > 0f)
            _bend = saved;
    }

    private float3 Direction(Slot upper, float3 reach, float3 normal)
    {
        var direction = reach - upper.GlobalPosition;
        float square = direction.LengthSquared;
        if (square < 1e-18f)
            return float3.Zero;
        float length = System.MathF.Sqrt(square);
        float x = (square + _upperSquare - _middleSquare) / 2f / length;
        float y = System.MathF.Sqrt(System.MathF.Max(0f, _upperSquare - x * x));
        var side = float3.Cross(direction / length, normal);
        return RigMath.Look(direction, side) * new float3(0f, y, x);
    }

    private float3 Modified(Slot upper)
    {
        float weight = RigMath.Clamp01(BendWeight.Value);
        if (weight <= 0f)
            return _bend;
        switch (Bend.Value)
        {
            case LimbBend.Current:
                return float3.Lerp(_bend, upper.GlobalRotation * _upperNormal, weight);
            case LimbBend.Parent:
                {
                    if (upper.Parent == null)
                        return _bend;
                    var parent = upper.Parent.GlobalRotation * _parentRest.Inverse;
                    return RigMath.Slerp(floatQ.Identity, (parent * _rootRest.Inverse).Normalized, weight) * _bend;
                }
            case LimbBend.Target:
                {
                    var turn = (_goalRotation * _endRest.Inverse).Normalized;
                    return RigMath.Slerp(floatQ.Identity, turn, weight) * _bend;
                }
            case LimbBend.Goal:
                {
                    if (BendGoal.Target is not { IsDestroyed: false } goal)
                        return _bend;
                    var normal = float3.Cross(goal.GlobalPosition - upper.GlobalPosition, Goal - upper.GlobalPosition);
                    if (normal.LengthSquared < 1e-18f)
                        return _bend;
                    return weight >= 1f ? normal : float3.Lerp(_bend, normal, weight);
                }
            default:
                return _bend;
        }
    }
}
