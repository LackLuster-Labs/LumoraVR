// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Math;

namespace Lumora.Core.Social;

// linear, same as the palette. rich text colours share the per-character list, so no conversion
public readonly struct BioInks
{
    public readonly color Link;
    public readonly color Code;
    public readonly color CodeMark;

    public BioInks(color link, color code, color codeMark)
    {
        Link = link;
        Code = code;
        CodeMark = codeMark;
    }
}
