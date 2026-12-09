// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Components;
using Lumora.Script;

namespace Lumora.Core.Scripting;

[Node("World/Slots/Hierarchy/Object Root", Capability.WorldRead, Description = "Finds the root of the whole object containing this slot, using an Object Root marker or a grabbable parent.",
    Keywords = "root of object, prop root, top of item")]
[Evaluates(Evaluation.Tree)]
[FormerName("SlotObjectRoot", Ports = "onlyExplicit=markedOnly")]
public sealed class FindObjectRoot : ReadNode
{
    [return: Port("root")]
    public static Slot? Run(ScriptContext ctx, Slot? slot, bool markedOnly = false)
    {
        if (!ScriptReads.Visible(ctx, slot))
            return null;
        for (var current = slot; current != null && !current.IsRootSlot; current = current.Parent)
        {
            if (current.GetComponent<ObjectRoot>() is { IsDestroyed: false }
                || (!markedOnly && current.GetComponent<Grabbable>() is { IsDestroyed: false }))
                return ScriptReads.Visible(ctx, current) ? current : slot;
        }
        return slot;
    }
}
