// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Lumora.Script;

namespace Lumora.Core.Scripting;

// host only, for the world's own scripts and the host's. null for a private session, a guest-made script, or any
// other machine
// the address carries the host's network addresses, only the host hands those out
[Node("World/Session/Join Link", Capability.WorldRead, Description = "The address others join this session by, for the world's own scripts and the host's, on the host.",
    Keywords = "session url, invite link, share link, address")]
public sealed class SessionJoinLink : ReadNode
{
    [return: Port("url")]
    public static Uri? Run(ScriptContext ctx, out bool found)
    {
        var link = ScriptSessionReads.JoinLink(ctx);
        found = link != null;
        return link;
    }
}
