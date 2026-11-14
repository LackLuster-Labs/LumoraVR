// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Threading.Tasks;
using Lumora.Core.Networking.Web;
using Lumora.Script;

namespace Lumora.Core.Scripting;

[Node("Network/WebSockets/Connect", Capability.Web, Description = "Opens a WebSocket connection and reports when it connects, fails or is denied by the user.",
    Keywords = "websocket, ws, socket, realtime, server connection")]
[Answers("connected", "failed", "denied")]
public sealed class ConnectWebSocket : AwaitNode<SocketOpened>
{
    public static void Start(ScriptContext ctx, AwaitTicket<SocketOpened> ticket, Uri? url, string? headers = null, string? protocols = null,
        float timeout = 30f)
    {
        var group = ctx.Group;
        var opening = ScriptWebSocket.ConnectAsync(url, headers, protocols, timeout, ctx.WebRequester, "a script",
            ctx.World.Name,
            (socket, text) => ScriptGroupEvents.Post(group, new SocketMessage(socket, text)),
            (socket, reason) => ScriptGroupEvents.Post(group, new SocketClosed(socket, reason)),
            ticket.Cancelled);
        opening.ContinueWith(done => Answer(ticket, done), TaskScheduler.Default);
    }

    private static void Answer(AwaitTicket<SocketOpened> ticket, Task<ScriptWebSocketResult> done)
    {
        var result = done.IsCompletedSuccessfully ? done.Result : null;
        if (ticket.Cancelled.IsCancellationRequested)
        {
            result?.Socket?.Close();
            ticket.Abandon();
            return;
        }
        if (result == null)
        {
            ticket.Answer("failed", new SocketOpened(null, "The websocket could not be opened"));
            return;
        }
        var exit = result.Outcome switch
        {
            WebOutcome.Response => "connected",
            WebOutcome.Denied => "denied",
            _ => "failed",
        };
        if (!ticket.Answer(exit, new SocketOpened(result.Socket, result.Error)))
            result.Socket?.Close();
    }
}
