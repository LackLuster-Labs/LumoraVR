// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Lumora.Core.Math;
using Lumora.Script;

namespace Lumora.Core.Components.Rig;

// Turn weights increase down the chain; the final bone takes the remainder. Pole aligns PoleAxis around the aim direction.
[ComponentCategory("Utility/Rig")]
public class AimChain : ChainSolver
{
    // the slot whose axis aims, usually the last bone
    public readonly SyncRef<Slot> Aimer = new();

    // in the aimers own space
    public readonly Sync<float3> Axis = new(new float3(0f, 0f, 1f));

    public readonly Sync<float3> PoleAxis = new(new float3(0f, 1f, 0f));

    public readonly SyncRef<Slot> Pole = new();

    public readonly Sync<float> PoleWeight = new(0f);

    // 1 keeps the aimer where it points, 0 lets it turn all the way round
    public readonly Sync<float> ClampWeight = new(0.1f);

    public readonly Sync<int> ClampSmoothing = new(2);

    public readonly Sync<int> Iterations = new(10);

    // degrees, stops iterating once the aim is this close
    [Quantity(typeof(AngleKind), "°", Stored = "deg")]
    public readonly Sync<float> Tolerance = new(0f);

    public readonly Sync<bool> UseLimits = new(true);

    private float3 _pole;
    private float _step = 1f;

    protected override bool Ready() => base.Ready() && Aimer.Target is { IsDestroyed: false };

    protected override void MoreLinks(RigLinks links)
    {
        links.Read(Pole.Target);
        links.Read(Aimer.Target);
    }

    private float3 AxisWorld(Slot aimer) => aimer.GlobalRotation * Axis.Value.Normalized;

    private float3 PoleAxisWorld(Slot aimer) => aimer.GlobalRotation * PoleAxis.Value.Normalized;

    protected override void Prime()
    {
        var aimer = Aimer.Target!;
        Goal = aimer.GlobalPosition + AxisWorld(aimer) * 3f;
        _pole = aimer.GlobalPosition + PoleAxisWorld(aimer) * 3f;
        _step = 1f / Bones.Count;
    }

    protected override void Solve(float delta)
    {
        var aimer = Aimer.Target;
        if (aimer == null || aimer.IsDestroyed || Axis.Value.LengthSquared < 1e-12f)
            return;
        if (PoleAxis.Value.LengthSquared < 1e-12f && PoleWeight.Value > 0f)
            return;
        if (Target.Target is { IsDestroyed: false } target)
            Goal = target.GlobalPosition;
        if (Pole.Target is { IsDestroyed: false } pole)
            _pole = pole.GlobalPosition;
        if (GoalWeight <= 0f)
            return;
        float weight = RigMath.Clamp01(GoalWeight);

        var clamped = Clamped(aimer);
        var dir = clamped - aimer.GlobalPosition;
        dir = RigMath.Slerp(AxisWorld(aimer) * dir.Length, dir, weight);
        clamped = aimer.GlobalPosition + dir;

        int iterations = System.Math.Max(0, Iterations.Value);
        float tolerance = Tolerance.Value;
        for (int i = 0; i < iterations; i++)
        {
            if (i >= 1 && tolerance > 0f && RigMath.Angle(AxisWorld(aimer), clamped - aimer.GlobalPosition) < tolerance)
                break;
            int last = Bones.Count - 1;
            for (int b = 0; b < last; b++)
                if (BoneAt(b) is { } bone)
                    TurnToward(clamped, bone, aimer, _step * (b + 1) * WeightAt(b));
            if (BoneAt(last) is { } end)
                TurnToward(clamped, end, aimer, WeightAt(last));
        }
    }

    private float3 Clamped(Slot aimer)
    {
        float clamp = RigMath.Clamp01(ClampWeight.Value);
        var axis = AxisWorld(aimer);
        var toGoal = Goal - aimer.GlobalPosition;
        if (clamp <= 0f)
            return Goal;
        if (clamp >= 1f)
            return aimer.GlobalPosition + axis * toGoal.Length;
        float angle = RigMath.Angle(axis, toGoal);
        float dot = 1f - angle / 180f;
        float targetClamp = clamp > 0f ? RigMath.Clamp01(1f - (clamp - dot) / (1f - dot)) : 1f;
        float clampMlp = clamp > 0f ? RigMath.Clamp01(dot / clamp) : 1f;
        for (int i = 0; i < ClampSmoothing.Value; i++)
            clampMlp = MathF.Sin(clampMlp * MathF.PI * 0.5f);
        return aimer.GlobalPosition + RigMath.Slerp(axis * 10f, toGoal, clampMlp * targetClamp);
    }

    private void TurnToward(float3 goal, Slot bone, Slot aimer, float weight)
    {
        if (weight >= 0f)
        {
            var turn = RigMath.FromTo(AxisWorld(aimer), goal - aimer.GlobalPosition);
            Turn(bone, weight >= 1f ? turn : RigMath.Nlerp(floatQ.Identity, turn, weight));
        }
        float poleWeight = PoleWeight.Value;
        if (poleWeight > 0f)
        {
            var normal = AxisWorld(aimer);
            var square = RigMath.Square(ref normal, _pole - aimer.GlobalPosition);
            var toPole = RigMath.FromTo(PoleAxisWorld(aimer), square);
            Turn(bone, RigMath.Nlerp(floatQ.Identity, toPole, weight * poleWeight));
        }
        if (UseLimits.Value && LimitOf(bone) is { } limit)
            limit.Apply();
    }
}
