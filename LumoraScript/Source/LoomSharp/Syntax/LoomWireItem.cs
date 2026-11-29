// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Script.LoomSharp;

// a wire whose owning node isnt in the graph, kept so a broken document survives
public sealed class LoomWireItem : LoomItem
{
    public bool IsFlow { get; set; }
    public LoomTarget From { get; set; } = null!;
    public LoomTarget To { get; set; } = null!;
}
