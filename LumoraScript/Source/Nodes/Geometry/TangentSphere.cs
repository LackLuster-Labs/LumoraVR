// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Math;

namespace Lumora.Script;

// a zero direction collapses the line to its point
[Node("Math/Geometry/Tangent Sphere", Description = "Finds the sphere around a centre that just touches a line, returning its radius and the touching point.")]
[FormerName("SphereForTangentLine", Ports = "linePoint=point,lineDirection=direction,tangentPoint=touchPoint")]
public sealed class TangentSphere : ValueNode
{
    public static void Run(float3 point, float3 direction, float3 center, out float3 touchPoint, out float radius)
    {
        var d = direction.Normalized;
        touchPoint = point + d * float3.Dot(center - point, d);
        radius = float3.Distance(center, touchPoint);
    }
}
