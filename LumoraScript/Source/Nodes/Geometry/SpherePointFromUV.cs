// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Lumora.Core.Math;

namespace Lumora.Script;

[Node("Math/Geometry/Sphere Point From UV", Description = "Finds a point and outward-facing rotation on a sphere from UV coordinates. V runs from the top pole to the bottom.")]
[FormerName("PointOnUVSphere")]
public sealed class SpherePointFromUV : ValueNode
{
    [return: Port("point")]
    public static float3 Run(float2 uv, out floatQ rotation, float radius = 1f)
    {
        float around = uv.x * (2f * MathF.PI);
        float down = uv.y * MathF.PI;
        float sinDown = MathF.Sin(down), cosDown = MathF.Cos(down);
        float sinAround = MathF.Sin(around), cosAround = MathF.Cos(around);

        var outward = new float3(sinDown * cosAround, cosDown, -sinDown * sinAround);
        var north = new float3(-cosDown * cosAround, sinDown, cosDown * sinAround);
        rotation = FacingRotation.Run(outward, north);
        return outward * radius;
    }
}
