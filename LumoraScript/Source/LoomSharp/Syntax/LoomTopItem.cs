// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Script.LoomSharp;

// a flowless node nothing reads: a display, a drive, or a value left over
public sealed class LoomTopItem : LoomItem
{
    public bool IsDrive { get; set; }

    // a call or an operator
    public LoomExpression Value { get; set; } = null!;
    public string? Alias { get; set; }
}
