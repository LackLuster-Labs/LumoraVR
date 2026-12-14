// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Script.LoomSharp;

// ref slot b0 = "Lamp/Bulb";  name is the binding's own, alias stands in for one text cant spell, path is a hint for
// whoever resolves it
public sealed class LoomRefItem : LoomItem
{
    public string Type { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string? Alias { get; set; }
    public string? Path { get; set; }
}
