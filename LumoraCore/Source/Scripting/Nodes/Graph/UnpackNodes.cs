// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Script;

namespace Lumora.Core.Scripting;

[Node("Graph/Unpack Nodes", Capability.WorldStructure, Description = "Brings out the cards of every node under a slot, where they stand.",
    Keywords = "unpack, unpack graph, edit script, open graph, show cards")]
public sealed class UnpackNodes : ActionNode
{
    [return: Port("count")]
    public static int Run(ScriptContext ctx, Slot? root) => ScriptGraphEditing.UnpackFor(ctx, root);
}
