// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Math;

namespace Lumora.Script;

// an empty box adds nothing, an unwired one is Empty Bounds
// a point always counts, an empty box grown to one becomes that point -xlinka
[Variadic]
[FormerName("GrowBoundsToPoint", Signature = "bounds,float3")]
[Node("Math/Bounds/Encapsulate Bounds", Description = "The smallest box holding both: two boxes, or a box grown just enough to hold a point.",
    Keywords = "bounding box, aabb, box, union, merge, combine, include point, add point")]
public sealed class EncapsulateBounds : ValueNode
{
    private const double Far = double.PositiveInfinity;

    [return: Port("bounds")]
    public static BoundingBox Run([Default(Far, Far, Far, -Far, -Far, -Far)] BoundingBox a,
        [Default(Far, Far, Far, -Far, -Far, -Far)] BoundingBox b)
    {
        // a box shrunk past itself is empty but not the infinite Empty Bounds, folding its corners in would skew the union -xlinka
        if (b.IsEmpty)
            return a;
        if (a.IsEmpty)
            return b;
        a.Encapsulate(b);
        return a;
    }

    [return: Port("grown")]
    public static BoundingBox Run([Default(Far, Far, Far, -Far, -Far, -Far)] BoundingBox bounds, float3 point)
    {
        if (bounds.IsEmpty)
            return new BoundingBox(point, point);
        bounds.Encapsulate(point);
        return bounds;
    }
}
