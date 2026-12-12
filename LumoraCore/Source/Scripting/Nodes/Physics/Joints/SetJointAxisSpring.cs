// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Components;
using Lumora.Script;

namespace Lumora.Core.Scripting;

// left, down and backward pick the same axis as their opposites and pull the other way - xlinka
[Node("Physics/Joints/Set Joint Axis Spring", Capability.Physics, Description = "Sets the spring on one axis of a six axis joint, pulling toward target: along it in metres, or turning about it in degrees, from where it was connected. Frequency is how many times a second it swings, the same whatever the bodies weigh, 0 switches that spring off. Damping ratio is how fast the swing dies away, 0 swings on, 1 settles with no overshoot.",
    Keywords = "six axis spring, axis spring, joint spring, spring target, return to centre, stiffness, damping")]
public sealed class SetJointAxisSpring : ActionNode
{
    public static void Run(ScriptContext ctx, Component? joint, SlotAxis axis = SlotAxis.Up, bool turn = true, float frequency = 2f,
        float dampingRatio = 0.5f, float target = 0f)
    {
        var found = ScriptJoints.Joint(ctx, joint);
        if (found == null || !ScriptJoints.Finite(ctx, frequency, "frequency") || !ScriptJoints.Finite(ctx, dampingRatio, "damping ratio")
            || !ScriptJoints.Finite(ctx, target, "target"))
            return;
        if (found is not SixAxisJoint six)
        {
            ctx.Fail($"{found.GetType().Name} is not a six axis joint");
            return;
        }
        if (frequency < 0f || dampingRatio < 0f)
        {
            ctx.Fail("a frequency or damping ratio is never below 0");
            return;
        }
        int index = ScriptJoints.Index(axis);
        if (ScriptJoints.Backwards(axis))
            target = -target;
        var frequencies = turn ? six.TurnSpringFrequency : six.MoveSpringFrequency;
        var ratios = turn ? six.TurnSpringDampingRatio : six.MoveSpringDampingRatio;
        var targets = turn ? six.TurnSpringTarget : six.MoveSpringTarget;
        var oldStiffness = turn ? six.TurnSpringStiffness : six.MoveSpringStiffness;
        var oldDamping = turn ? six.TurnSpringDamping : six.MoveSpringDamping;
        ScriptJoints.Check(ctx, frequencies, ratios, targets, oldStiffness, oldDamping);
        // an old save's spring still waiting on that axis goes too, or it would come back
        if (frequency == 0f)
        {
            oldStiffness.Value = ScriptJoints.WithLane(oldStiffness.Value, index, 0f);
            oldDamping.Value = ScriptJoints.WithLane(oldDamping.Value, index, 0f);
        }
        // the ratio and target first, so a spring switched on starts on what it was given
        ratios.Value = ScriptJoints.WithLane(ratios.Value, index, dampingRatio);
        targets.Value = ScriptJoints.WithLane(targets.Value, index, target);
        frequencies.Value = ScriptJoints.WithLane(frequencies.Value, index, frequency);
    }
}
