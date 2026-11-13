// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Math;

namespace Lumora.Script;

// touching edges don't overlap, a zero-area rect never overlaps
[Node("Math/Rects/Overlaps", Description = "Whether the two share some area; rects that only touch at an edge do not count. Intersects under Bounds is looser: boxes that only touch count.",
    Keywords = "rectangle, intersects, collide")]
public sealed class RectsOverlap : ValueNode
{
    [return: Port("overlap")]
    public static bool Run(Rect a, Rect b) => !a.IsEmpty && !b.IsEmpty && a.Overlaps(b);
}
