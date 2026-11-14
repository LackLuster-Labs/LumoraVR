// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Lumora.Core.Components.Network;
using Lumora.Script;

namespace Lumora.Core.Scripting;

[Node("Network/WebSockets/On Client Connected", Description = "The websocket client bound as its source connected, on the machine that holds it.",
    Keywords = "ws, socket, open")]
[SourcedEvent("websocketClient")]
public sealed class OnWebSocketClientConnected : EventNode<ClientConnected>
{
    public static void Listen(EventHearing<ClientConnected> hearing)
    {
        if (hearing.Source is not WebSocketClient { IsDestroyed: false } source)
            return;
        Action<WebSocketClient> heard = client => hearing.Raise(new ClientConnected(client));
        source.Connected += heard;
        hearing.Until(() => source.Connected -= heard);
    }
}
