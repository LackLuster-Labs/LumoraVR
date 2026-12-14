// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Math;

namespace Lumora.Script;

// matrix is read as an affine transform, a projective bottom row is ignored. an empty box stays empty
[Node("Math/Bounds/Transform Bounds", Description = "The box around this one after the matrix moves, turns and scales it: exactly the box around its eight corners carried through.",
    Keywords = "bounding box, aabb, box")]
public sealed class TransformBounds : ValueNode
{
    [return: Port("transformed")]
    public static BoundingBox Run(BoundingBox bounds, [Default(1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1)] float4x4 matrix) => bounds.Transformed(matrix);
}
