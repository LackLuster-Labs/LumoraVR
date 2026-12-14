// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Math;

namespace Lumora.Script;

[Node("Color/Lerp HDR Color", Hidden = true, Description = "Retired: use Lerp, which blends HDR colours the same way. Blends between two HDR colours, keeping brightness values above 1; left unset, the ends here are black and white.")]
public sealed class LerpHdrColor : ValueNode
{
    [return: Port("color")]
    public static colorHDR Run([Default(0, 0, 0, 1)] colorHDR a, [Default(1)] colorHDR b, float t) => colorHDR.Lerp(a, b, t);
}
