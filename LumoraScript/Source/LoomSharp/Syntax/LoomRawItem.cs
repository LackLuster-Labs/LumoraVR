// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Collections.Generic;

namespace Lumora.Script.LoomSharp;

// a node spelled out whole, for one this build cant read or one whose wires no other form can carry
public sealed class LoomRawItem : LoomItem
{
    public string Alias { get; set; } = string.Empty;
    public string Type { get; set; } = string.Empty;
    public string? Signature { get; set; }
    public int? Version { get; set; }
    public List<LoomArgument> Arguments { get; } = new();
    public List<LoomRawExit> Exits { get; } = new();
}
