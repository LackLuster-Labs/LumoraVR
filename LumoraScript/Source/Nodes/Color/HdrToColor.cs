// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Math;

namespace Lumora.Script;

[Node("Color/Conversion/To Color", Description = "Every channel clamped to 0 to 1, alpha included.",
    Keywords = "clamp color, ldr, hdr to color, saturate")]
public sealed class HdrToColor : ValueNode
{
    [return: Port("color")]
    public static color Run(colorHDR value)
        => new(ColorModels.Unit(value.r), ColorModels.Unit(value.g), ColorModels.Unit(value.b), ColorModels.Unit(value.a));
}
