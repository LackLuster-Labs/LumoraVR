// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Math;

namespace Lumora.Script;

[Node("Color/Lerp Color", Hidden = true, Description = "Retired: use Lerp, which blends colours the same way. Blends between two colours using a blend amount, with 0 giving the first and 1 the second; left unset, the ends here are black and white.")]
public sealed class LerpColor : ValueNode
{
    [return: Port("color")]
    public static color Run([Default(0, 0, 0, 1)] color a, [Default(1)] color b, float t) => color.Lerp(a, b, t);
}
