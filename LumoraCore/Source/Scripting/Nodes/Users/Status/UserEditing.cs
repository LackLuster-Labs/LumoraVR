// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Script;

namespace Lumora.Core.Scripting;

// kept so saved graphs still load, answers who can build here, the same people builders only things let in - xlinka
[Node("Users/State/Can Build", Capability.UsersRead, Hidden = true, Description = "Retired: whether a person can build here, the host or a role that edits the world. Builders Only things answer the same people.")]
public sealed class UserEditing : ReadNode
{
    [return: Port("on")]
    public static bool Run(ScriptContext ctx, User? user)
        => ScriptReads.Visible(ctx, user) && BuilderAccess.Allows(user);
}
