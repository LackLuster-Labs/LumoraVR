// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Components;
using Lumora.Script;

namespace Lumora.Core.Scripting;

[Node("Physics/Joints/Set Joint Motor", Capability.Physics, Description = "Switches a hinge's or a slider's motor and sets its speed, degrees or metres a second, and the most it may push, newton metres or newtons. A six axis joint takes Set Joint Axis Motor.",
    Keywords = "joint motor, hinge motor, spin, drive joint, servo")]
public sealed class SetJointMotor : ActionNode
{
    public static void Run(ScriptContext ctx, Component? joint, bool on = true, float speed = 0f, float force = 0f)
    {
        var found = ScriptJoints.Joint(ctx, joint);
        if (found == null || !ScriptJoints.Finite(ctx, speed, "speed") || !ScriptJoints.Finite(ctx, force, "force"))
            return;
        switch (found)
        {
            case HingeJoint hinge:
                ScriptJoints.Check(ctx, hinge.UseMotor, hinge.MotorSpeed, hinge.MotorTorque);
                hinge.UseMotor.Value = on;
                hinge.MotorSpeed.Value = speed;
                hinge.MotorTorque.Value = force;
                break;
            case SliderJoint slider:
                ScriptJoints.Check(ctx, slider.UseMotor, slider.MotorSpeed, slider.MotorForce);
                slider.UseMotor.Value = on;
                slider.MotorSpeed.Value = speed;
                slider.MotorForce.Value = force;
                break;
            default:
                ctx.Fail($"{found.GetType().Name} has no single motor");
                break;
        }
    }
}
