// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Script;

namespace Lumora.Core.Scripting;

[Node("World/Slots/Hierarchy/Set Child Index", Capability.WorldStructure, Description = "Swaps a slot with the child at index in its parent's child list, 0 for the first; every other child keeps its place. Fails for an index outside the children.",
    Keywords = "reorder, swap, move up, move down, sort, child order")]
public sealed class SetSlotChildIndex : ActionNode
{
    public static void Run(ScriptContext ctx, Slot? slot, int index)
    {
        if (ScriptReads.Reached(ctx, slot))
            ScriptSlotWrites.SetChildIndex(ctx, slot!, index);
    }
}
