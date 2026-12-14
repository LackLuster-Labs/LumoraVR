// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Collections.Generic;

namespace Lumora.Script.LoomSharp;

// one script as text: items in reading order, then the layout and order tables that carry what the code doesnt
public sealed class LoomUnit : LoomSyntax
{
    public int Version { get; set; } = 1;
    public List<LoomItem> Items { get; } = new();
    public List<LoomLayoutLine> Layout { get; } = new();
    public bool HasLayout { get; set; }
    public int[]? NodeOrder { get; set; }
    public int[]? DataOrder { get; set; }
    public int[]? FlowOrder { get; set; }

    // // lines before the first item and after the last, kept with the graph rather than any one node
    public string? Header { get; set; }
    public string? Footer { get; set; }
}
