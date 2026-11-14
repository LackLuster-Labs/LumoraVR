// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Script;

namespace Lumora.Core.Scripting;

[Node("Users/Status/Is Live", Capability.UsersRead, Description = "Whether a person is live on camera, as their own machine says and their nametag shows it.",
    Keywords = "streaming, on air, broadcasting, recording")]
public sealed class UserLive : ReadNode
{
    [return: Port("live")]
    public static bool Run(ScriptContext ctx, User? user)
        => ScriptReads.Visible(ctx, user) && user!.IsLive.Value;
}
