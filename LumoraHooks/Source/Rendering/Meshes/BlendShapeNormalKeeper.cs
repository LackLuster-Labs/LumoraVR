// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Godot.Hooks;

// Missing normal morphs carry the base normal, producing base * (1 + sum(weights)) before normalization. A sum of -1 produces NaN. - xlinka
// An extra shape restores negative weight sums to zero; its weight stays zero for nonnegative sums. - xlinka
internal static class BlendShapeNormalKeeper
{
    // last in a builds names, the leading control character keeps it apart from any shape a mesh brings
    public const string Name = "\u0001keep normals";

    // what the keeper is set to, for the sum of the weights the gpu draws
    public static float WeightFor(float drawnSum) => drawnSum < 0f ? -drawnSum : 0f;
}
