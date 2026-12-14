// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Math;
using Lumora.Script;

namespace Lumora.Core.Components;

// slides along Axis without turning, positions are metres along it from where it was connected - xlinka
[ComponentCategory("Physics/Joints")]
public class SliderJoint : PhysicsJoint
{
    public readonly Sync<bool> UseLimits;

    [Quantity(typeof(DistanceKind))]
    public readonly Sync<float> LowerLimit;

    [Quantity(typeof(DistanceKind))]
    public readonly Sync<float> UpperLimit;

    public readonly Sync<bool> UseMotor;

    [Quantity(typeof(SpeedKind))]
    public readonly Sync<float> MotorSpeed;

    // newtons the motor may use to reach its speed
    [Quantity(typeof(ForceKind))]
    public readonly Sync<float> MotorForce;

    public SliderJoint()
    {
        UseLimits = new Sync<bool>(this, true);
        LowerLimit = new Sync<float>(this, -0.5f);
        UpperLimit = new Sync<float>(this, 0.5f);
        UseMotor = new Sync<bool>(this, false);
        MotorSpeed = new Sync<float>(this, 0.5f);
        MotorForce = new Sync<float>(this, 50f);
    }
}
