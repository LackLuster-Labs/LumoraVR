// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Lumora.Core.Components.Network;
using Lumora.Script;

namespace Lumora.Core.Scripting;

// no wire on the user = the machine this flow runs on, so a graph firing on every machine wants Only Host
// on its start. wired to a user who left = nobody and the client goes off
// the prompt still comes before any connection
[Node("Network/WebSockets/Connect Client", Capability.Web, Description = "Points a websocket client at a URL and the user whose machine holds the connection. That user is asked first. No URL keeps the one it has.",
    Keywords = "ws, socket, client, holder, realtime")]
[FormerName("ConnectWebSocketClient", Ports = "handlingUser=holder")]
public sealed class PointWebSocketClient : ActionNode
{
    public static void Run(ScriptContext ctx, WebSocketClient? client, Uri? url, [TellsUnwired] User? holder)
    {
        if (client == null)
        {
            ctx.Fail("no websocket client");
            return;
        }
        var user = ctx.TookUnwired ? ctx.MachineUser : holder;
        if (url != null)
            ScriptWrites.Write(ctx, client.URL, url);
        ScriptWrites.WriteReference(ctx, client.HandlingUser, user);
    }
}
