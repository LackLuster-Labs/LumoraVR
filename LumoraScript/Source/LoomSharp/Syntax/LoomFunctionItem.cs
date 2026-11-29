// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Collections.Generic;

namespace Lumora.Script.LoomSharp;

// Parameters null = a Function with no "sig" at all, an empty list = "|"
public sealed class LoomFunctionItem : LoomItem
{
    public string? Name { get; set; }
    public string? Alias { get; set; }
    public List<LoomParameter>? Parameters { get; set; }
    public List<LoomParameter> Results { get; } = new();
    public LoomBlock Body { get; set; } = new();
}
