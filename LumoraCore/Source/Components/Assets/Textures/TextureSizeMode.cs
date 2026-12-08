// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Core.Components.Assets;

// TextureSizeValue output = pixels, height of 1, width of 1, or length of 1
public enum TextureSizeMode
{
    [OldName("Absolute")]
    Pixels,
    [OldName("UnitHeight")]
    HeightOne,
    [OldName("UnitWidth")]
    WidthOne,
    [OldName("Normalized")]
    LengthOne,
}
