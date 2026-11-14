// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Script;

namespace Lumora.Core.Scripting;

[Node("Users/Movement/On Ground", Capability.UsersRead, Description = "Whether a person stands on something, and the slot of what they stand on.",
    Keywords = "grounded, standing, falling, airborne, in air")]
public sealed class UserOnGround : ReadNode
{
    [return: Port("grounded")]
    public static bool Run(ScriptContext ctx, User? user, out Slot? ground)
    {
        ground = null;
        return ScriptReads.Visible(ctx, user) && ScriptMotion.Grounded(ctx, user!, out ground);
    }
}
