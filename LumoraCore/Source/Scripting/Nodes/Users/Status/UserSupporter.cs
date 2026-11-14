// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Script;

namespace Lumora.Core.Scripting;

// only what the nametag already shows everyone, tier and account stay private
[Node("Users/Status/Is Supporter", Capability.UsersRead, Description = "Whether a person's account is a supporter of the game, as their nametag shows it. A guest never is.",
    Keywords = "patron, patreon, subscriber, badge")]
public sealed class UserSupporter : ReadNode
{
    [return: Port("supporter")]
    public static bool Run(ScriptContext ctx, User? user)
        => ScriptReads.Visible(ctx, user) && !user!.IsGuest && user.IsSupporter.Value;
}
