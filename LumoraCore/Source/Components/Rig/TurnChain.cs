// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Math;

namespace Lumora.Core.Components.Rig;

// CCD runs from the tip parent to the root, scaling each turn toward the goal by its bone weight. Lower weights can reduce overshoot near the tip.
[ComponentCategory("Utility/Rig")]
public class TurnChain : ChainSolver
{
    public readonly Sync<int> Iterations = new(4);

    public readonly Sync<float> Tolerance = new(0f);

    public readonly Sync<bool> UseLimits = new(true);

    private float3 _lastLocal;
    private float _length;

    protected override void Prime()
    {
        Goal = BoneAt(Bones.Count - 1)!.GlobalPosition;
        _length = 0f;
        for (int i = 0; i < Bones.Count - 1; i++)
            _length += float3.Distance(BoneAt(i)!.GlobalPosition, BoneAt(i + 1)!.GlobalPosition);
    }

    protected override void Solve(float delta)
    {
        if (GoalWeight <= 0f || Bones.Count < 2)
            return;
        GoalWeight = RigMath.Clamp01(GoalWeight);
        if (Target.Target is { IsDestroyed: false } target)
            Goal = target.GlobalPosition;
        var root = BoneAt(0)!;
        var tip = BoneAt(Bones.Count - 1)!;
        var nudge = Iterations.Value > 1 ? ReachChain.Singularity(this, root, tip, Goal, _length, UseLimits.Value) : float3.Zero;
        float tolerance = Tolerance.Value;
        for (int i = 0; i < Iterations.Value; i++)
        {
            if (nudge.LengthSquared == 0f && i >= 1 && tolerance > 0f && (Local(root, tip) - _lastLocal).LengthSquared < tolerance * tolerance)
                break;
            _lastLocal = Local(root, tip);
            Pass(i == 0 ? Goal + nudge : Goal, tip);
        }
        _lastLocal = Local(root, tip);
    }

    private static float3 Local(Slot root, Slot tip) => root.GlobalRotation.Inverse * (tip.GlobalPosition - root.GlobalPosition);

    private void Pass(float3 goal, Slot tip)
    {
        for (int i = Bones.Count - 2; i >= 0; i--)
        {
            var bone = BoneAt(i);
            if (bone == null)
                continue;
            float weight = WeightAt(i) * GoalWeight;
            if (weight > 0f)
            {
                var toTip = tip.GlobalPosition - bone.GlobalPosition;
                var toGoal = goal - bone.GlobalPosition;
                var wanted = (RigMath.FromTo(toTip, toGoal) * bone.GlobalRotation).Normalized;
                bone.SetGlobalRotationSilently(weight >= 1f ? wanted : RigMath.Nlerp(bone.GlobalRotation, wanted, weight));
            }
            if (UseLimits.Value && LimitOf(bone) is { } limit)
                limit.Apply();
        }
    }
}
