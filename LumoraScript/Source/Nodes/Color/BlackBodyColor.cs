// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Math;

namespace Lumora.Script;

[Node("Color/Black Body Color", Description = "Calculates the glow colour of a hot object from its temperature in kelvin.",
    Keywords = "temperature, kelvin")]
public sealed class BlackBodyColor : ValueNode
{
    [return: Port("color")]
    public static color Run(float kelvin = 6500f) => VisibleSpectrum.BlackBody(kelvin);
}
