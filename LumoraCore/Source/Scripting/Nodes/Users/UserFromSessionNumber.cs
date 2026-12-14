// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Script;

namespace Lumora.Core.Scripting;

[Node("Users/Searching/User From Session Number", Capability.UsersRead, Description = "The user in the session with this Session Number, nobody when no one has it.",
    Keywords = "user by number, player by number, find user, session id")]
public sealed class UserFromSessionNumber : ReadNode
{
    [return: Port("user")]
    public static User? Run(ScriptContext ctx, int number)
    {
        if (number <= 0)
            return null;
        foreach (var user in ScriptReads.Users(ctx))
        {
            if (user.AllocationID.Value + 1 == number && UserSessionNumber.Known(user))
                return user;
        }
        return null;
    }
}
