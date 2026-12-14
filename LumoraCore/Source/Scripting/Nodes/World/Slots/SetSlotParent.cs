// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Script;

namespace Lumora.Core.Scripting;

// no wire on parent = world root. a wire that resolves to nothing fails, so a saved card with a dead parent can't
// dump the slot at root
// in place keeps the world pose, off keeps the local pose under the new parent
[Node("World/Slots/Hierarchy/Set Parent", Capability.WorldStructure, Description = "Moves a slot under another, or under the world root when parent has no wire.",
    Keywords = "parent, reparent, attach, move under, make child")]
public sealed class SetSlotParent : ActionNode
{
    public static void Run(ScriptContext ctx, Slot? slot, [TellsUnwired] Slot? parent, bool inPlace = true)
    {
        if (parent == null && !ctx.TookUnwired && !ScriptReads.Reached(ctx, parent, "parent"))
            return;
        ScriptWrites.Reparent(ctx, slot, parent, inPlace);
    }
}
