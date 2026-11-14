// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Lumora.Core.Components.Network;
using Lumora.Script;

namespace Lumora.Core.Scripting;

[Node("Network/WebSockets/On Client Closed", Description = "The websocket client bound as its source lost its connection, whichever side closed it. It connects again by itself after its retry time.",
    Keywords = "ws, socket, disconnected")]
[SourcedEvent("websocketClient")]
public sealed class OnWebSocketClientClosed : EventNode<ClientClosed>
{
    public static void Listen(EventHearing<ClientClosed> hearing)
    {
        if (hearing.Source is not WebSocketClient { IsDestroyed: false } source)
            return;
        Action<WebSocketClient, string> heard = (client, reason) => hearing.Raise(new ClientClosed(client, reason));
        source.Closed += heard;
        hearing.Until(() => source.Closed -= heard);
    }
}
