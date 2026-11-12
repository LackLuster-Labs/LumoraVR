// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Script;

// Once, Toggle or Cooldown state in an exported global so a live graph swap carries it to the same node and kind in
// the new graph
// also holds the extra globals for one that keeps more than one
public sealed record ScriptMemoryEntry(string NodeId, FlowShapeKind Kind, string Export)
{
    public System.Collections.Generic.IReadOnlyList<string> Also { get; init; } = System.Array.Empty<string>();
}
