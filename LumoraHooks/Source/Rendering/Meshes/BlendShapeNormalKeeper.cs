// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Godot.Hooks;

internal static class BlendShapeNormalKeeper
{
    public const string Name = "\u0001keep normals";

    // oct packing loses delta length so each shape carries the full direction. subtract the extra copies of the base - xlinka
    public static float WeightFor(float drawnSum) => -drawnSum;
}
