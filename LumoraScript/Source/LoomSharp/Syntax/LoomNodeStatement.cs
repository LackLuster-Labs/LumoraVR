// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Collections.Generic;

namespace Lumora.Script.LoomSharp;

// one flow node. Keyword null is the plain call form with labelled exit blocks, otherwise if, while, repeat, for,
// foreach, sequence, waiting or pulse
public sealed class LoomNodeStatement : LoomStatement
{
    public string? Keyword { get; set; }
    public LoomCall? Call { get; set; }
    public string? Alias { get; set; }
    public bool UsesVar { get; set; }
    public LoomBlock? Main { get; set; }
    public LoomBlock? Else { get; set; }
    public List<LoomBlock> Steps { get; } = new();
    public List<LoomExitBlock> Exits { get; } = new();
}
