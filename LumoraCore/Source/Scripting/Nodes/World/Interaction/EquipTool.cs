// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Components.Interaction;
using Lumora.Core.Input;
using Lumora.Script;

namespace Lumora.Core.Scripting;

[Node("Interaction/Tools/Equip Tool", Capability.UsersAffect, Description = "Puts the tool on the slot into a hand of the person at this machine; a side of None is the hand they use most. What that hand held is put away. A tool in someone else's hand stays there.",
    Keywords = "give tool, equip, hold tool, hand tool")]
public sealed class EquipTool : ActionNode
{
    [return: Port("equipped")]
    public static bool Run(ScriptContext ctx, User? user, Slot? tool, Chirality side = Chirality.None)
    {
        if (!ScriptReads.HereFor(ctx, user) || !ScriptReads.Reached(ctx, tool, "tool"))
            return false;
        if (tool!.GetComponent<ToolItem>() is not { IsDestroyed: false } item)
        {
            ctx.Fail($"{ScriptReads.Named(tool)} is not a tool");
            return false;
        }
        var hand = ScriptHands.Hand(ctx, user, side == Chirality.None ? user!.PrimaryHand.Value : side);
        if (hand == null)
        {
            ctx.Fail("the user has no hand for it here");
            return false;
        }
        if (ScriptUserActions.EquipTool(ctx.World, user!, hand, item))
            return true;
        ctx.Fail($"{ScriptReads.Named(tool)} did not go into the hand");
        return false;
    }
}
