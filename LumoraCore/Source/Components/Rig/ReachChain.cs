// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Math;

namespace Lumora.Core.Components.Rig;

// Forward/backward reaching solves joint points before rotating bones onto them. With limits, the forward pass adjusts the downstream chain to retain its tip position.
[ComponentCategory("Utility/Rig")]
public class ReachChain : ChainSolver
{
    public readonly Sync<int> Iterations = new(4);

    public readonly Sync<float> Tolerance = new(0f);

    public readonly Sync<bool> UseLimits = new(false);

    private float3[] _points = System.Array.Empty<float3>();
    private floatQ[] _turns = System.Array.Empty<floatQ>();
    private float[] _lengths = System.Array.Empty<float>();
    private float3[] _axes = System.Array.Empty<float3>();
    private bool[] _limited = System.Array.Empty<bool>();
    private float _chain;
    private float3 _lastLocal;

    // a hub moves the first bone, it reads this between its rounds
    internal float3 RootPoint => _points.Length > 0 ? _points[0] : float3.Zero;

    internal ReachHub? Hub;

    public override bool RigLive => Hub is { IsDestroyed: false } && Holders.Count == 0 ? false : base.RigLive;

    protected override void Prime()
    {
        Goal = BoneAt(Bones.Count - 1)!.GlobalPosition;
        Size();
    }

    private void Size()
    {
        int n = Bones.Count;
        if (_points.Length != n)
        {
            _points = new float3[n];
            _turns = new floatQ[n];
            _lengths = new float[n];
            _axes = new float3[n];
            _limited = new bool[n];
        }
    }

    protected override void Solve(float delta)
    {
        if (GoalWeight <= 0f || Bones.Count < 2)
            return;
        GoalWeight = RigMath.Clamp01(GoalWeight);
        Begin();
        if (Target.Target is { IsDestroyed: false } target)
            Goal = target.GlobalPosition;
        var root = BoneAt(0)!;
        var tip = BoneAt(Bones.Count - 1)!;
        var nudge = Iterations.Value > 1 ? Singularity(this, root, tip, Goal, _chain, UseLimits.Value) : float3.Zero;
        float tolerance = Tolerance.Value;
        for (int i = 0; i < Iterations.Value; i++)
        {
            if (nudge.LengthSquared == 0f && i >= 1 && tolerance > 0f && (Local() - _lastLocal).LengthSquared < tolerance * tolerance)
                break;
            _lastLocal = Local();
            Forward(i == 0 ? Goal + nudge : Goal);
            Backward(BoneAt(0)!.GlobalPosition);
        }
        Finish();
    }

    private float3 Local()
    {
        var root = BoneAt(0)!;
        return root.GlobalRotation.Inverse * (BoneAt(Bones.Count - 1)!.GlobalPosition - root.GlobalPosition);
    }

    // the goal the chain is after this frame, its target if it has one
    internal float3 GoalNow => Target.Target is { IsDestroyed: false } target ? target.GlobalPosition : Goal;

    // reads the bones into the points, a hub calls this before its rounds
    internal void Begin()
    {
        Size();
        _chain = 0f;
        int n = Bones.Count;
        for (int i = 0; i < n; i++)
        {
            var bone = BoneAt(i)!;
            _points[i] = bone.GlobalPosition;
            _turns[i] = bone.GlobalRotation;
            if (i < n - 1)
            {
                var next = BoneAt(i + 1)!.GlobalPosition;
                _lengths[i] = float3.Distance(_points[i], next);
                _axes[i] = bone.GlobalRotation.Inverse * (next - _points[i]);
                _chain += _lengths[i];
            }
        }
    }

    // writes the points back onto the bones
    internal void Finish()
    {
        int n = Bones.Count;
        var root = BoneAt(0)!;
        root.SetGlobalPositionSilently(_points[0]);
        if (!UseLimits.Value)
        {
            for (int i = 0; i < n - 1; i++)
            {
                var bone = BoneAt(i)!;
                var turn = RigMath.FromTo(bone.GlobalRotation * _axes[i], _points[i + 1] - bone.GlobalPosition);
                Turn(bone, turn);
            }
        }
        else
        {
            for (int i = 0; i < n - 1; i++)
                BoneAt(i)!.SetGlobalRotationSilently(_turns[i]);
        }
        _lastLocal = Local();
    }

    internal void Forward(float3 goal)
    {
        int n = Bones.Count;
        _points[n - 1] = float3.Lerp(_points[n - 1], goal, GoalWeight);
        for (int i = 0; i < n; i++)
            _limited[i] = false;
        for (int i = n - 2; i >= 0; i--)
        {
            _points[i] = Joint(_points[i], _points[i + 1], _lengths[i]);
            LimitForward(i, i + 1);
        }
        LimitForward(0, 0);
    }

    internal void Backward(float3 start)
    {
        if (UseLimits.Value)
        {
            BackwardLimited(start);
            return;
        }
        _points[0] = start;
        for (int i = 1; i < Bones.Count; i++)
            _points[i] = Joint(_points[i], _points[i - 1], _lengths[i - 1]);
    }

    private static float3 Joint(float3 from, float3 toward, float length)
    {
        var d = from - toward;
        float l = d.Length;
        return l < 1e-9f ? toward : toward + d * (length / l);
    }

    private floatQ ParentTurn(int index)
    {
        if (index > 0)
            return _turns[index - 1];
        return BoneAt(0)!.Parent?.GlobalRotation ?? floatQ.Identity;
    }

    private void LimitForward(int rotateBone, int limitBone)
    {
        if (!UseLimits.Value || BoneAt(limitBone) is not { } limitSlot || LimitOf(limitSlot) is not { } limit)
            return;
        int n = Bones.Count;
        var tipBefore = _points[n - 1];
        for (int i = rotateBone; i < n - 1; i++)
        {
            if (_limited[i])
                break;
            var fromTo = RigMath.FromTo(_turns[i] * _axes[i], _points[i + 1] - _points[i]);
            _turns[i] = (fromTo * _turns[i]).Normalized;
        }
        var parent = ParentTurn(limitBone);
        var after = limit.Limited((parent.Inverse * _turns[limitBone]).Normalized, out bool changed);
        if (changed)
        {
            if (limitBone < n - 1)
            {
                var wanted = (parent * after).Normalized;
                var change = RigMath.Between(_turns[limitBone], wanted);
                _turns[limitBone] = wanted;
                for (int i = limitBone + 1; i < n; i++)
                    _turns[i] = (change * _turns[i]).Normalized;
                AroundPoint(limitBone, change);
                var back = RigMath.FromTo(_points[n - 1] - _points[rotateBone], tipBefore - _points[rotateBone]);
                for (int i = rotateBone; i < n; i++)
                    _turns[i] = (back * _turns[i]).Normalized;
                AroundPoint(rotateBone, back);
                var shift = tipBefore - _points[n - 1];
                for (int i = rotateBone; i < n; i++)
                    _points[i] += shift;
            }
            else
            {
                _turns[limitBone] = (parent * after).Normalized;
            }
        }
        _limited[limitBone] = true;
    }

    private void BackwardLimited(float3 start)
    {
        int n = Bones.Count;
        _points[0] = start;
        for (int i = 0; i < n - 1; i++)
        {
            var next = Joint(_points[i + 1], _points[i], _lengths[i]);
            var swing = RigMath.FromTo(_turns[i] * _axes[i], next - _points[i]);
            var wanted = (swing * _turns[i]).Normalized;
            if (BoneAt(i) is { } bone && LimitOf(bone) is { } limit)
            {
                var parent = ParentTurn(i);
                wanted = (parent * limit.Limited((parent.Inverse * wanted).Normalized, out _)).Normalized;
            }
            var fromTo = RigMath.Between(_turns[i], wanted);
            _turns[i] = (fromTo * _turns[i]).Normalized;
            AroundPoint(i, fromTo);
        }
        for (int i = 0; i < n; i++)
            _turns[i] = RigMath.Look(_turns[i] * new float3(0f, 0f, 1f), _turns[i] * new float3(0f, 1f, 0f));
    }

    private void AroundPoint(int index, floatQ turn)
    {
        for (int i = index + 1; i < Bones.Count; i++)
            _points[i] = _points[index] + turn * (_points[i] - _points[index]);
    }

    // a chain lying straight at a goal along its own line can never bend, so the first round aims a little off it
    internal static float3 Singularity(ChainSolver solver, Slot root, Slot tip, float3 goal, float chain, bool useLimits)
    {
        int n = solver.Bones.Count;
        if (n < 2 || solver.BoneAt(n - 2) is not { } beforeTip)
            return float3.Zero;
        float lastLength = float3.Distance(beforeTip.GlobalPosition, tip.GlobalPosition);
        var toTip = tip.GlobalPosition - root.GlobalPosition;
        var toGoal = goal - root.GlobalPosition;
        float tipDistance = toTip.Length, goalDistance = toGoal.Length;
        if (tipDistance < goalDistance || tipDistance < chain - lastLength * 0.1f || tipDistance == 0f || goalDistance == 0f)
            return float3.Zero;
        if (float3.Dot(toTip / tipDistance, toGoal / goalDistance) < 0.999f)
            return float3.Zero;
        var direction = toGoal / goalDistance;
        var secondary = RigMath.Shuffled(direction);
        if (useLimits && LimitOf(beforeTip) is HingeLimit hinge)
            secondary = beforeTip.GlobalRotation * hinge.Axis.Value;
        // negated, the cross product runs the other way round in this frame and the nudge is a plain direction
        return -float3.Cross(direction, secondary) * lastLength * 0.5f;
    }
}
