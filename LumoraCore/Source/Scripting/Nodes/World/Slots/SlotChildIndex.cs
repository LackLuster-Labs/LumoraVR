// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Script;

namespace Lumora.Core.Scripting;

// -1 for root, invisible slots and local-only children of shared slots - xlinka
[Node("World/Slots/Hierarchy/Child Index", Capability.WorldRead, Description = "Returns a slot's position in its parent's child list, starting at zero.")]
[Evaluates(Evaluation.Tree)]
public sealed class SlotChildIndex : ReadNode
{
    [return: Port("index")]
    public static int Run(ScriptContext ctx, Slot? slot)
    {
        if (!ScriptReads.Visible(ctx, slot) || slot!.Parent is not { } parent)
            return -1;
        var children = parent.Children;
        for (int i = 0; i < children.Count; i++)
        {
            if (ReferenceEquals(children[i], slot))
                return i;
        }
        return -1;
    }
}
