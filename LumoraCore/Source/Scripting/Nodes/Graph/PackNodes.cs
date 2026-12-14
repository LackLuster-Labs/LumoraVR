// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Script;

namespace Lumora.Core.Scripting;

[Node("Graph/Pack Nodes", Capability.WorldStructure, Description = "Puts away the cards of every node under a slot. The nodes stay there and keep running.",
    Keywords = "pack, pack graph, close graph, hide cards, finish editing")]
public sealed class PackNodes : ActionNode
{
    [return: Port("count")]
    public static int Run(ScriptContext ctx, Slot? root) => ScriptGraphEditing.PackFor(ctx, root);
}
