// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Script;

namespace Lumora.Core.Scripting;

// retired, Self into User Of does the same. kept so saved cards still run -xlinka
[Node("Users/Searching/User Of Self", Capability.UsersRead, Hidden = true, Description = "Who wears or holds the object these nodes are packed into; nobody while it sits in the world. Retired: wire Self into User Of instead.")]
public sealed class UserOfSelf : ReadNode
{
    [return: Port("user")]
    public static User? Run(ScriptContext ctx) => UserOf.Run(ctx, ctx.Self);
}
