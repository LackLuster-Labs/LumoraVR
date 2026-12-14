// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Math;

namespace Lumora.Script;

// edge counts as inside. negative width/height is the same area, From XYWH can make one and Ray Rect Intersection
// takes it
// Rect.Contains stays strict, a collapsed panel has to take no hits
[Node("Math/Rects/Contains Point", Description = "Checks whether a point is inside or on the edge of a rectangle.",
    Keywords = "rectangle, inside, hit test")]
public sealed class RectContainsPoint : ValueNode
{
    [return: Port("contains")]
    public static bool Run(Rect rect, float2 point)
    {
        float farX = rect.x + rect.width;
        float farY = rect.y + rect.height;
        return point.x >= System.MathF.Min(rect.x, farX) && point.x <= System.MathF.Max(rect.x, farX)
            && point.y >= System.MathF.Min(rect.y, farY) && point.y <= System.MathF.Max(rect.y, farY);
    }
}
