// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Core.Assets;

// fallback fonts are local and never synchronized - xlinka
public interface IFontFallbackSource
{
    // null when no font on this machine has it or the one that does is still loading, see Pending
    FontAsset? FontFor(int codepoint);

    bool Pending(int codepoint);

    // bumps when a font that was loading becomes drawable
    int Generation { get; }
}

public static class FontFallback
{
    public static IFontFallbackSource? Source { get; set; }

    // drawn as nothing and taking no room, so joiners variation selectors bidi controls and soft hyphen
    public static bool IsInvisible(int codepoint) => codepoint switch
    {
        0x00AD or 0x034F or 0x061C or 0x180E or 0xFEFF => true,
        >= 0x200B and <= 0x200F => true,
        >= 0x202A and <= 0x202E => true,
        >= 0x2060 and <= 0x206F => true,
        >= 0xFE00 and <= 0xFE0F => true,
        >= 0xE0000 and <= 0xE0FFF => true,
        _ => false,
    };
}
