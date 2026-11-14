// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Input;
using Lumora.Script;

namespace Lumora.Core.Scripting;

[Node("Interaction/Tools/Put Away Tool", Capability.UsersAffect, Description = "Empties a tool from a hand of the person at this machine; a side of None is both. It goes where their tools wait, or stays in the world by the hand with drop.",
    Keywords = "dequip, unequip, stash tool, drop tool, take tool away")]
public sealed class PutAwayTool : ActionNode
{
    [return: Port("putAway")]
    public static bool Run(ScriptContext ctx, User? user, Chirality side = Chirality.None, bool drop = false)
    {
        if (!ScriptReads.HereFor(ctx, user))
            return false;
        bool any = false;
        foreach (var each in side == Chirality.None ? new[] { Chirality.Right, Chirality.Left } : new[] { side })
        {
            var hand = ScriptHands.Hand(ctx, user, each);
            if (hand != null && ScriptHands.ToolOf(hand) != null)
                any |= ScriptUserActions.PutAwayTool(ctx.World, user!, hand, drop);
        }
        if (!any)
            ctx.Fail("no tool in that hand");
        return any;
    }
}
