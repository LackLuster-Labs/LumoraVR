// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Collections.Generic;
using Lumora.Core.Components;
using Lumora.Core.Components.Interaction;
using Lumora.Core.Input;
using Lumora.Script;

namespace Lumora.Core.Scripting;

[Node("Interaction/Grabbing/Held In Hand", Capability.UsersRead, Description = "The slots of the grabbables a person holds in one hand, or in either with a side of None.",
    Keywords = "what is held, grabbed objects")]
public sealed class HeldInHand : ReadNode
{
    [return: Port("held")]
    public static ScriptList<Slot> Run(ScriptContext ctx, User? user, Chirality side = Chirality.Right)
    {
        var held = new ScriptList<Slot>(ctx.Collections);
        if (side == Chirality.None)
        {
            Collect(ctx, ScriptHands.Hand(ctx, user, Chirality.Left), held);
            Collect(ctx, ScriptHands.Hand(ctx, user, Chirality.Right), held);
        }
        else
        {
            Collect(ctx, ScriptHands.Hand(ctx, user, side), held);
        }
        return held;
    }

    // grabbables under a grabber plus the local grabbers own hold, covers a grab that leaves the item in place
    private static void Collect(ScriptContext ctx, HandTool? hand, ScriptList<Slot> into)
    {
        var grabbers = new List<Grabber>(2);
        ScriptHands.GrabbersOf(hand, grabbers);
        foreach (var grabber in grabbers)
        {
            foreach (var grabbable in grabber.Slot.GetComponentsInChildren<Grabbable>())
            {
                if (!grabbable.IsDestroyed && ReferenceEquals(grabbable.Grabber, grabber))
                    Keep(ctx, grabbable.Slot, into);
            }
            // an item held by its physics stays out in the world, only its GripPull is under the hand
            foreach (var pull in grabber.Slot.GetComponentsInChildren<GripPull>())
            {
                if (pull.Counts && pull.Item.Target is { IsDestroyed: false } item)
                    Keep(ctx, item.Slot, into);
            }
            foreach (var grabbable in grabber.GrabbedObjects)
            {
                if (grabbable is Component { IsDestroyed: false } component && ReferenceEquals(grabbable.Grabber, grabber))
                    Keep(ctx, component.Slot, into);
            }
        }
    }

    private static void Keep(ScriptContext ctx, Slot slot, ScriptList<Slot> into)
    {
        if (ScriptReads.Visible(ctx, slot) && !into.Contains(slot))
            into.Add(slot);
    }
}
