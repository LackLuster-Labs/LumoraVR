// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Script;

namespace Lumora.Core.Scripting;

// the context menu is a user's way out of whatever a world does, so a world flow can't hold it shut
[Node("Users/Status/Close Context Menu", Capability.UsersAffect, Description = "Closes the context menu of the person at this machine, if they set this off with their own hands or it runs on something of their own that they wear. closed says whether it was open.",
    Keywords = "dismiss menu, hide menu, shut radial menu")]
public sealed class CloseContextMenu : ActionNode
{
    [return: Port("closed")]
    public static bool Run(ScriptContext ctx, User? user)
    {
        if (!ScriptReads.HereFor(ctx, user))
            return false;
        if (!ScriptEventRules.PersonChose(ctx))
        {
            ctx.Fail("only the person can close their own menu, by something they do themselves");
            return false;
        }
        if (ScriptReads.RootOf(user)?.ContextMenu is not { IsDestroyed: false } menu)
        {
            ctx.Fail("the user has no context menu here");
            return false;
        }
        bool wasOpen = menu.IsShown;
        menu.Close();
        return wasOpen;
    }
}
