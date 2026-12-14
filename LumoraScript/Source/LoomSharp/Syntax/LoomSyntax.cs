// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Script.LoomSharp;

// where a piece of text came from, LoomSpan.None for one the printer made
public abstract class LoomSyntax
{
    public LoomSpan Span { get; set; } = LoomSpan.None;

    // // lines above it and the one at the end of its line, the text after the slashes. a statement or item only
    public string? Note { get; set; }
    public string? EndNote { get; set; }
}
