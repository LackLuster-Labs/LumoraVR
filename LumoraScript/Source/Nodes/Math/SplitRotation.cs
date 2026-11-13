// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Math;

namespace Lumora.Script;

[Node("Math/Rotations/Split Rotation", Description = "The four numbers a rotation holds, x, y, z and w, as they are.",
    Keywords = "quaternion, xyzw, components, unpack rotation")]
public sealed class SplitRotation : ValueNode
{
    public static void Run([Default(0, 0, 0, 1)] floatQ rotation, out float x, out float y, out float z, out float w)
    {
        x = rotation.x;
        y = rotation.y;
        z = rotation.z;
        w = rotation.w;
    }
}
