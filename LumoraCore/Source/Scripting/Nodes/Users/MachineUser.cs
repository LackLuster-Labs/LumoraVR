// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Script;

namespace Lumora.Core.Scripting;

[Node("Users/Searching/Local User", Capability.UsersRead, Description = "The person at this machine. A flow someone set off with their hands runs on their machine, so here it is them.",
    Keywords = "me, myself, player, self, this user, viewer")]
public sealed class MachineUser : ReadNode
{
    [return: Port("user")]
    public static User? Run(ScriptContext ctx)
    {
        var user = ctx.MachineUser;
        return ScriptReads.Visible(ctx, user) ? user : null;
    }
}
