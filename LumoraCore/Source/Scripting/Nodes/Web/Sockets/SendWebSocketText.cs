// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Threading.Tasks;
using Lumora.Core.Components.Network;
using Lumora.Core.Networking.Web;
using Lumora.Script;

namespace Lumora.Core.Scripting;

// fails when closed, over 64 Ki chars, or past 30 s. sends on one socket stay in order
// a client component also fails on every machine but the handling user's, and while not connected -xlinka
[Node("Network/WebSockets/Send Text", Capability.Web, Description = "Sends text over a WebSocket, a script's own socket or a websocket client component, and reports whether the send succeeded. A client only sends from the machine holding its connection.",
    Keywords = "ws, socket, realtime, client")]
[FormerName("SendWebSocketClientText", Signature = "websocketClient,string")]
[Answers("sent", "failed")]
public sealed class SendWebSocketText : AwaitNode<SocketSent>
{
    public static void Start(AwaitTicket<SocketSent> ticket, ScriptWebSocket? socket, string? text)
    {
        if (socket == null)
        {
            ticket.Answer("failed", new SocketSent("No websocket"));
            return;
        }
        Answer(ticket, socket.SendAsync(text, ticket.Cancelled));
    }

    public static void Start(AwaitTicket<SocketSent> ticket, WebSocketClient? client, string? text)
    {
        if (client == null)
        {
            ticket.Answer("failed", new SocketSent("No websocket client"));
            return;
        }
        Answer(ticket, client.SendAsync(text, ticket.Cancelled));
    }

    private static void Answer(AwaitTicket<SocketSent> ticket, Task<string?> sending)
    {
        sending.ContinueWith(done =>
        {
            if (ticket.Cancelled.IsCancellationRequested)
            {
                ticket.Abandon();
                return;
            }
            var error = done.IsCompletedSuccessfully ? done.Result : "The message could not be sent";
            ticket.Answer(error == null ? "sent" : "failed", new SocketSent(error ?? string.Empty));
        }, TaskScheduler.Default);
    }
}
