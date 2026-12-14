// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Math;

namespace Lumora.Script;

[Node("Color/Wavelength Color", Description = "Converts a wavelength of visible light in nanometres into a colour.",
    Keywords = "spectrum, rainbow, nanometers, light")]
public sealed class WavelengthColor : ValueNode
{
    [return: Port("color")]
    public static color Run(float nanometers = 550f) => VisibleSpectrum.Wavelength(nanometers);
}
