// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Components;
using Lumora.Script;

namespace Lumora.Core.Scripting;

[Node("Physics/Joints/Set Joint Limits", Capability.Physics, Description = "Sets how far a hinge may turn, degrees, or a slider may slide, metres, from where it was connected, and switches the limits. A distance joint takes them as its shortest and longest length and is always limited. A six axis joint takes Set Joint Axis Limits.",
    Keywords = "joint limit, hinge limit, door stop, slider range, rope length")]
public sealed class SetJointLimits : ActionNode
{
    public static void Run(ScriptContext ctx, Component? joint, bool on = true, float lower = 0f, float upper = 0f)
    {
        var found = ScriptJoints.Joint(ctx, joint);
        if (found == null || !ScriptJoints.Finite(ctx, lower, "lower") || !ScriptJoints.Finite(ctx, upper, "upper"))
            return;
        if (lower > upper)
        {
            ctx.Fail("lower is past upper");
            return;
        }
        switch (found)
        {
            case HingeJoint hinge:
                ScriptJoints.Check(ctx, hinge.UseLimits, hinge.LowerAngle, hinge.UpperAngle);
                hinge.UseLimits.Value = on;
                hinge.LowerAngle.Value = lower;
                hinge.UpperAngle.Value = upper;
                break;
            case SliderJoint slider:
                ScriptJoints.Check(ctx, slider.UseLimits, slider.LowerLimit, slider.UpperLimit);
                slider.UseLimits.Value = on;
                slider.LowerLimit.Value = lower;
                slider.UpperLimit.Value = upper;
                break;
            case DistanceJoint distance:
                if (lower < 0f)
                {
                    ctx.Fail("a length is never below 0");
                    return;
                }
                ScriptJoints.Check(ctx, distance.MinDistance, distance.MaxDistance);
                distance.MinDistance.Value = lower;
                distance.MaxDistance.Value = upper;
                break;
            default:
                ctx.Fail($"{found.GetType().Name} has no single pair of limits");
                break;
        }
    }
}
