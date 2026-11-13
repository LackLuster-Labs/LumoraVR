// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Math;

namespace Lumora.Script;

// taken as is, not normalised, so Split Rotation numbers round-trip to the same rotation
// unwired w is 1, so nothing wired is identity -xlinka
[Node("Math/Rotations/Make Rotation", Description = "A rotation from the four numbers it holds, x, y, z and w, taken as they are.",
    Keywords = "quaternion, xyzw, components, pack rotation")]
public sealed class MakeRotation : ValueNode
{
    [return: Port("rotation")]
    public static floatQ Run(float x, float y, float z, float w = 1f) => new(x, y, z, w);
}
