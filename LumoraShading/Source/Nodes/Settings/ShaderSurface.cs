// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Shading;

// Cutout drops pixels with alpha under the clip value, see-through kinds blend and draw after everything solid
public enum ShaderSurface : byte
{
    Opaque,
    Cutout,
    Transparent,
    Additive,
    Multiply,
}
