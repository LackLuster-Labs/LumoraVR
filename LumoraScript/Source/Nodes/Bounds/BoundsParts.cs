// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Math;

namespace Lumora.Script;

// size is full width/height/depth, extents half of it
// an empty box has min at +inf, max at -inf, and a NaN centre
[Node("Math/Bounds/Bounds Parts", Description = "Splits a bounding box into its corners, centre, size and half-size extents.",
    Keywords = "bounding box, aabb, box, center, size, extents, min, max")]
public sealed class BoundsParts : ValueNode
{
    public static void Run(BoundingBox bounds, out float3 center, out float3 size, out float3 extents, out float3 min, out float3 max)
    {
        center = bounds.Center;
        size = bounds.Size;
        extents = bounds.Extents;
        min = bounds.Min;
        max = bounds.Max;
    }
}
