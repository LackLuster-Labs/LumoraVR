// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Components;
using Lumora.Script;

namespace Lumora.Core.Scripting;

// left, down and backward pick the same axis as their opposites and drive the other way - xlinka
[Node("Physics/Joints/Set Joint Axis Motor", Capability.Physics, Description = "Sets the motor on one axis of a six axis joint: along it in metres a second and newtons, or turning about it in degrees a second and newton metres. Force 0 switches that motor off.",
    Keywords = "six axis motor, axis drive, joint motor")]
public sealed class SetJointAxisMotor : ActionNode
{
    public static void Run(ScriptContext ctx, Component? joint, SlotAxis axis = SlotAxis.Up, bool turn = true, float speed = 0f, float force = 0f)
    {
        var found = ScriptJoints.Joint(ctx, joint);
        if (found == null || !ScriptJoints.Finite(ctx, speed, "speed") || !ScriptJoints.Finite(ctx, force, "force"))
            return;
        if (found is not SixAxisJoint six)
        {
            ctx.Fail($"{found.GetType().Name} is not a six axis joint");
            return;
        }
        int index = ScriptJoints.Index(axis);
        if (ScriptJoints.Backwards(axis))
            speed = -speed;
        var speeds = turn ? six.TurnMotorSpeed : six.MoveMotorSpeed;
        var forces = turn ? six.TurnMotorTorque : six.MoveMotorForce;
        ScriptJoints.Check(ctx, speeds, forces);
        speeds.Value = ScriptJoints.WithLane(speeds.Value, index, speed);
        forces.Value = ScriptJoints.WithLane(forces.Value, index, System.MathF.Max(0f, force));
    }
}
