// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Lumora.Core.Math;

namespace Lumora.Script;

// angular velocity is the spin axis by the right-hand rule, length in degrees/s
// unwired drag is 0, a steady spin. zero spin or zero time turns nothing, negative time turns back -xlinka
[FormerName("AngularVelocityTurn", Values = "drag=0")]
[Node("Math/Physics/Spin Rotation", Description = "Where a spin has turned to after seconds while drag slows it, and the spin left by then. With no drag it is how far a steady spin turns.",
    Keywords = "torque, angular drag, spin down, delta rotation, spin, rotation per second")]
public sealed class SpinRotation : ValueNode
{
    [return: Port("rotation")]
    public static floatQ Run(float3 angularVelocity, float drag, float seconds, out float3 spin)
    {
        double u = (double)drag * seconds;
        double fade = Math.Exp(-u);
        spin = new float3((float)(angularVelocity.x * fade), (float)(angularVelocity.y * fade), (float)(angularVelocity.z * fade));

        double x = angularVelocity.x, y = angularVelocity.y, z = angularVelocity.z;
        double degrees = Math.Sqrt(x * x + y * y + z * z) * seconds * DragMath.Coast(u);
        return RotationMath.FromAxis(x, y, z, degrees * (Math.PI / 180d));
    }
}
