// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Math;

namespace Lumora.Script;

// a 4x4 inverts whole, bottom row included. a singular matrix gives the zero matrix, a zero rotation gives identity -xlinka
[FormerName("InverseRotation", Signature = "floatQ")]
[Node("Math/Matrices/Inverse", Description = "The matrix or rotation that undoes this one: the two multiplied give the identity.",
    Keywords = "invert, inverse matrix, undo transform, invert rotation, undo rotation, conjugate")]
public sealed class MatrixInverse : ValueNode
{
    [return: Port("inverse")] public static float2x2 Run(float2x2 matrix) => matrix.Inverse;
    [return: Port("inverse")] public static float3x3 Run(float3x3 matrix) => matrix.Inverse;
    [return: Port("inverse")] public static float4x4 Run(float4x4 matrix) => matrix.GeneralInverse;
    [return: Port("inverse")] public static floatQ Run([Default(0, 0, 0, 1)] floatQ rotation) => rotation.Inverse;
}
