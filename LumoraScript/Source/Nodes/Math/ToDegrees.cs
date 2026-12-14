// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Lumora.Core.Math;

namespace Lumora.Script;

// vectors per lane
[Node("Math/Trigonometry/To Degrees", Description = "An angle in radians as degrees: pi is 180, so what Asin, Acos and Atan2 give fits the degrees rotations take.",
    Keywords = "radians to degrees, rad to deg, rad2deg, convert angle, angle units, deg")]
public sealed class ToDegrees : ValueNode
{
    [return: Port("degrees")] public static float Run(float radians) => radians * (180f / MathF.PI);
    [return: Port("degrees")] public static double Run(double radians) => radians * (180d / Math.PI);
    [return: Port("degrees")] public static float2 Run(float2 radians) => new(Run(radians.x), Run(radians.y));
    [return: Port("degrees")] public static float3 Run(float3 radians) => new(Run(radians.x), Run(radians.y), Run(radians.z));
    [return: Port("degrees")] public static float4 Run(float4 radians) => new(Run(radians.x), Run(radians.y), Run(radians.z), Run(radians.w));
}
