// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Script.LoomSharp;

// a labelled chain other flow jumps into with goto, or with no label one nothing flows into (unreached)
public sealed class LoomChainItem : LoomItem
{
    public string? Label { get; set; }
    public LoomBlock Body { get; set; } = new();
}
