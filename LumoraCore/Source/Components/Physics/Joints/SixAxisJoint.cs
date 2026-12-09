// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Math;
using Lumora.Script;

namespace Lumora.Core.Components;

// each of the six ways a body can move set on its own, along and about the joint frames x, y (Axis) and z
// a vector field holds one number per axis. a motor runs while its force is above 0, a spring while its stiffness is
// a spring pulls to its target, a motor drives at its speed, both on one axis drive to the target at most that fast
// angles count counter-clockwise looking down each axis - xlinka
[ComponentCategory("Physics/Joints")]
public class SixAxisJoint : PhysicsJoint
{
    public readonly Sync<JointAxisMode> MoveX;
    public readonly Sync<JointAxisMode> MoveY;
    public readonly Sync<JointAxisMode> MoveZ;
    public readonly Sync<JointAxisMode> TurnX;
    public readonly Sync<JointAxisMode> TurnY;
    public readonly Sync<JointAxisMode> TurnZ;

    [Quantity(typeof(DistanceKind))]
    public readonly Sync<float3> MoveLower;
    [Quantity(typeof(DistanceKind))]
    public readonly Sync<float3> MoveUpper;

    [Quantity(typeof(AngleKind), "°", Stored = "deg")]
    public readonly Sync<float3> TurnLower;
    [Quantity(typeof(AngleKind), "°", Stored = "deg")]
    public readonly Sync<float3> TurnUpper;

    // metres per second, and newtons at most
    [Quantity(typeof(SpeedKind))]
    public readonly Sync<float3> MoveMotorSpeed;
    public readonly Sync<float3> MoveMotorForce;

    // degrees per second, and newton metres at most
    public readonly Sync<float3> TurnMotorSpeed;
    public readonly Sync<float3> TurnMotorTorque;

    // newtons per metre, newton seconds per metre, metres
    public readonly Sync<float3> MoveSpringStiffness;
    public readonly Sync<float3> MoveSpringDamping;
    [Quantity(typeof(DistanceKind))]
    public readonly Sync<float3> MoveSpringTarget;

    // newton metres per radian, newton metre seconds per radian, degrees
    public readonly Sync<float3> TurnSpringStiffness;
    public readonly Sync<float3> TurnSpringDamping;
    [Quantity(typeof(AngleKind), "°", Stored = "deg")]
    public readonly Sync<float3> TurnSpringTarget;

    public SixAxisJoint()
    {
        MoveX = new Sync<JointAxisMode>(this, JointAxisMode.Locked);
        MoveY = new Sync<JointAxisMode>(this, JointAxisMode.Locked);
        MoveZ = new Sync<JointAxisMode>(this, JointAxisMode.Locked);
        TurnX = new Sync<JointAxisMode>(this, JointAxisMode.Free);
        TurnY = new Sync<JointAxisMode>(this, JointAxisMode.Free);
        TurnZ = new Sync<JointAxisMode>(this, JointAxisMode.Free);
        MoveLower = new Sync<float3>(this, new float3(-0.5f, -0.5f, -0.5f));
        MoveUpper = new Sync<float3>(this, new float3(0.5f, 0.5f, 0.5f));
        TurnLower = new Sync<float3>(this, new float3(-45f, -45f, -45f));
        TurnUpper = new Sync<float3>(this, new float3(45f, 45f, 45f));
        MoveMotorSpeed = new Sync<float3>(this, float3.Zero);
        MoveMotorForce = new Sync<float3>(this, float3.Zero);
        TurnMotorSpeed = new Sync<float3>(this, float3.Zero);
        TurnMotorTorque = new Sync<float3>(this, float3.Zero);
        MoveSpringStiffness = new Sync<float3>(this, float3.Zero);
        MoveSpringDamping = new Sync<float3>(this, float3.Zero);
        MoveSpringTarget = new Sync<float3>(this, float3.Zero);
        TurnSpringStiffness = new Sync<float3>(this, float3.Zero);
        TurnSpringDamping = new Sync<float3>(this, float3.Zero);
        TurnSpringTarget = new Sync<float3>(this, float3.Zero);
    }

    public Sync<JointAxisMode> Mode(int axis, bool turn) => axis switch
    {
        0 => turn ? TurnX : MoveX,
        1 => turn ? TurnY : MoveY,
        _ => turn ? TurnZ : MoveZ,
    };
}
