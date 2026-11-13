// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Lumora.Core.Math;

namespace Lumora.Script;

// axis length doesn't matter, a zero axis turns nothing. unwired axis is up
[Node("Math/Rotations/Axis Angle", Description = "A turn of degrees about axis, the same way From Euler turns about each of its axes.")]
public sealed class AxisAngle : ValueNode
{
    [return: Port("rotation")]
    public static floatQ Run([Default(0, 1, 0)] float3 axis, float degrees) => RotationMath.FromAxis(axis.x, axis.y, axis.z, degrees * (Math.PI / 180d));
}
