// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Script.LoomSharp;

// stored int presses = 0;  Name is the node's "name" value, null when it has none, Alias the symbol then
public sealed class LoomDeclarationItem : LoomItem
{
    public LoomDeclarationKind Kind { get; set; }
    public string Type { get; set; } = string.Empty;
    public string? Name { get; set; }
    public string? Alias { get; set; }
    public LoomExpression? Initial { get; set; }
}
