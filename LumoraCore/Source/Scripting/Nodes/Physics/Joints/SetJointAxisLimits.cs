// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Components;
using Lumora.Script;

namespace Lumora.Core.Scripting;

[Node("Physics/Joints/Set Joint Axis Limits", Capability.Physics, Description = "Sets one axis of a six axis joint: locked, limited between lower and upper, or free. Along the axis in metres, turning about it in degrees, from where it was connected.",
    Keywords = "six axis limit, lock axis, free axis, joint limit")]
public sealed class SetJointAxisLimits : ActionNode
{
    public static void Run(ScriptContext ctx, Component? joint, SlotAxis axis = SlotAxis.Up, bool turn = true, JointAxisMode mode = JointAxisMode.Limited,
        float lower = 0f, float upper = 0f)
    {
        var found = ScriptJoints.Joint(ctx, joint);
        if (found == null || !ScriptJoints.Finite(ctx, lower, "lower") || !ScriptJoints.Finite(ctx, upper, "upper"))
            return;
        if (found is not SixAxisJoint six)
        {
            ctx.Fail($"{found.GetType().Name} is not a six axis joint");
            return;
        }
        if (lower > upper)
        {
            ctx.Fail("lower is past upper");
            return;
        }
        int index = ScriptJoints.Index(axis);
        var field = six.Mode(index, turn);
        var lowers = turn ? six.TurnLower : six.MoveLower;
        var uppers = turn ? six.TurnUpper : six.MoveUpper;
        ScriptJoints.Check(ctx, field, lowers, uppers);
        field.Value = mode;
        lowers.Value = ScriptJoints.WithLane(lowers.Value, index, lower);
        uppers.Value = ScriptJoints.WithLane(uppers.Value, index, upper);
    }
}
