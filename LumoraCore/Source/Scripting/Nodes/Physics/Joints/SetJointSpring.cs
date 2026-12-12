// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Components;
using Lumora.Script;

namespace Lumora.Core.Scripting;

[Node("Physics/Joints/Set Joint Spring", Capability.Physics, Description = "Sets a distance joint's spring past its shortest and longest length: frequency is how many times a second it swings back, the same whatever the bodies weigh, 0 for a hard stop, and damping ratio how fast that dies away, 0 swings on, 1 settles with no overshoot. A six axis joint takes Set Joint Axis Spring.",
    Keywords = "joint spring, rope spring, bungee, elastic, springy rope, distance spring, stiffness, damping")]
public sealed class SetJointSpring : ActionNode
{
    public static void Run(ScriptContext ctx, Component? joint, float frequency = 2f, float dampingRatio = 0.5f)
    {
        var found = ScriptJoints.Joint(ctx, joint);
        if (found == null || !ScriptJoints.Finite(ctx, frequency, "frequency") || !ScriptJoints.Finite(ctx, dampingRatio, "damping ratio"))
            return;
        if (found is not DistanceJoint distance)
        {
            ctx.Fail(found is SixAxisJoint ? "a six axis joint takes Set Joint Axis Spring" : $"{found.GetType().Name} has no spring");
            return;
        }
        if (frequency < 0f || dampingRatio < 0f)
        {
            ctx.Fail("a frequency or damping ratio is never below 0");
            return;
        }
        ScriptJoints.Check(ctx, distance.SpringFrequency, distance.SpringDampingRatio, distance.Stiffness, distance.Damping);
        // an old save's spring still waiting goes too, or it would come back
        if (frequency == 0f)
        {
            distance.Stiffness.Value = 0f;
            distance.Damping.Value = 0f;
        }
        distance.SpringDampingRatio.Value = dampingRatio;
        distance.SpringFrequency.Value = frequency;
    }
}
