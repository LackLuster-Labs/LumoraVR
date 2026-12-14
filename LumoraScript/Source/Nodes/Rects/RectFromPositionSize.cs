// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Math;

namespace Lumora.Script;

[FormerName("RectFromXYWH", Signature = "float,float,float,float")]
[Node("Math/Rects/Rect From Position Size", Description = "Creates a rectangle from a corner position and its width and height, as two vectors or as x, y, width and height.",
    Keywords = "rectangle, xywh")]
public sealed class RectFromPositionSize : ValueNode
{
    [return: Port("rect")]
    public static Rect Run(float2 position, float2 size) => new(position, size);

    // x and y are the corner the width and height are measured from
    [return: Port("rect")]
    public static Rect Run(float x, float y, float width, float height) => new(x, y, width, height);
}
