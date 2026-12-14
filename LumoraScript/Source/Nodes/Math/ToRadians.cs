// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Lumora.Core.Math;

namespace Lumora.Script;

// vectors per lane
[Node("Math/Trigonometry/To Radians", Description = "An angle in degrees as radians: 180 is pi, the angle Sin, Cos and Tan take.",
    Keywords = "degrees to radians, deg to rad, deg2rad, convert angle, angle units, rad")]
public sealed class ToRadians : ValueNode
{
    [return: Port("radians")] public static float Run(float degrees) => degrees * (MathF.PI / 180f);
    [return: Port("radians")] public static double Run(double degrees) => degrees * (Math.PI / 180d);
    [return: Port("radians")] public static float2 Run(float2 degrees) => new(Run(degrees.x), Run(degrees.y));
    [return: Port("radians")] public static float3 Run(float3 degrees) => new(Run(degrees.x), Run(degrees.y), Run(degrees.z));
    [return: Port("radians")] public static float4 Run(float4 degrees) => new(Run(degrees.x), Run(degrees.y), Run(degrees.z), Run(degrees.w));
}
