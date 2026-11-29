// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Script.LoomSharp;

// a flowless node read in several places, worked out again at every step that reads it
public sealed class LoomLetItem : LoomItem
{
    public string Name { get; set; } = string.Empty;
    // a call or an operator, the node it makes is the one the name stands for
    public LoomExpression Value { get; set; } = null!;
}
