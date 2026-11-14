// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Components;
using Lumora.Script;

namespace Lumora.Core.Scripting;

[Node("Interaction/Grabbing/Grab Settings", Capability.WorldRead, Description = "Reads an object's grab options, including priority, scaling, remote grabbing and whether it can be taken from another hand.")]
public sealed class GrabSettings : ReadNode
{
    [return: Port("grabbable")]
    public static bool Run(ScriptContext ctx, Slot? slot, out int priority, out bool scalable, out bool receivable, out bool stealable,
        out bool handOnly)
    {
        priority = 0;
        scalable = false;
        receivable = false;
        stealable = false;
        handOnly = false;
        if (!ScriptReads.Visible(ctx, slot) || ScriptHands.GrabbableAt(slot) is not { } grabbable
            || !ScriptReads.Visible(ctx, grabbable as Component))
            return false;
        priority = grabbable.GrabPriority;
        scalable = grabbable.Scalable;
        receivable = grabbable.Receivable;
        stealable = grabbable.CanBeStolen;
        handOnly = grabbable.AllowOnlyPhysicalGrab;
        // switched off is how a world locks a prop in place, its options still read
        return grabbable is not Grabbable own || (own.Enabled.Value && own.AllowGrab.Value);
    }
}
