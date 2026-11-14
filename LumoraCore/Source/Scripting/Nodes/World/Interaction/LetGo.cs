// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Input;
using Lumora.Script;

namespace Lumora.Core.Scripting;

[Node("Interaction/Grabbing/Let Go", Capability.UsersAffect, Description = "One hand of whoever set the call off, else of the user at this machine, or both with a side of None, lets go of whatever it holds, as opening the grip does. From the host this reaches them on their own machine.",
    Keywords = "drop, release, unhold, force drop")]
public sealed class LetGo : ActionNode
{
    [return: Port("released")]
    public static bool Run(ScriptContext ctx, Chirality side = Chirality.Right)
    {
        if (!ctx.CausedHere)
        {
            var cause = ctx.Cause!;
            if (ScriptUserAsks.Away(ctx, cause))
                return ScriptUserAsks.Send(ctx, cause, new ScriptUserAsks.Request(ScriptUserAskKind.LetGo) { Side = side });
            ctx.Fail(!ScriptReads.Visible(ctx, cause) ? "whoever set it off has left" : $"{ScriptReads.Named(cause)} is not at this machine");
            return false;
        }
        var user = ctx.World.LocalUser;
        if (!ctx.IsMachineUser(user) || user!.Root is not { IsDestroyed: false } root)
        {
            ctx.Fail("no one is at this machine");
            return false;
        }
        if (!ScriptUserActions.LetGo(ctx.World, user, root, side))
        {
            ctx.Fail("no hand to let go with");
            return false;
        }
        return true;
    }
}
