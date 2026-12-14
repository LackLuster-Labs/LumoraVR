// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Math;
using Lumora.Script;

namespace Lumora.Core.Components;

// turns about Axis through Anchor only, angles count counter-clockwise looking down the axis and 0 is where it was
// connected - xlinka
[ComponentCategory("Physics/Joints")]
public class HingeJoint : PhysicsJoint
{
    public readonly Sync<bool> UseLimits;

    [Quantity(typeof(AngleKind), "°", Stored = "deg")]
    public readonly Sync<float> LowerAngle;

    [Quantity(typeof(AngleKind), "°", Stored = "deg")]
    public readonly Sync<float> UpperAngle;

    public readonly Sync<bool> UseMotor;

    // degrees per second
    public readonly Sync<float> MotorSpeed;

    // newton metres the motor may use to reach its speed
    [Quantity(typeof(TorqueKind))]
    public readonly Sync<float> MotorTorque;

    public HingeJoint()
    {
        UseLimits = new Sync<bool>(this, false);
        LowerAngle = new Sync<float>(this, -90f);
        UpperAngle = new Sync<float>(this, 90f);
        UseMotor = new Sync<bool>(this, false);
        MotorSpeed = new Sync<float>(this, 90f);
        MotorTorque = new Sync<float>(this, 10f);
    }
}
