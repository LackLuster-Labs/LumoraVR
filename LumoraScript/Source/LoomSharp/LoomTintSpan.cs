// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Script.LoomSharp;

// Start is an offset in the whole text, so a line coloured on its own lines up with the caret
public readonly record struct LoomTintSpan(int Start, int Length, LoomTint Tint)
{
    public int End => Start + Length;
}
