// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Script.LoomSharp;

// a symbol, or @id for a node by its id when no symbol names it
public sealed class LoomNameExpression : LoomExpression
{
    public string Name { get; set; } = string.Empty;
    public bool IsNodeId { get; set; }
}
