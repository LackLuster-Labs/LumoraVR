// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Lumora.Core.Components.Network;
using Lumora.Script;

namespace Lumora.Core.Scripting;

[Node("Network/WebSockets/On Client Text", Description = "A text message came in on the websocket client bound as its source, on the machine that holds it.",
    Keywords = "ws, socket, message, realtime")]
[SourcedEvent("websocketClient")]
public sealed class OnWebSocketClientText : EventNode<ClientText>
{
    public static void Listen(EventHearing<ClientText> hearing)
    {
        if (hearing.Source is not WebSocketClient { IsDestroyed: false } source)
            return;
        Action<WebSocketClient, string> heard = (client, text) => hearing.Raise(new ClientText(client, text));
        source.TextMessageReceived += heard;
        hearing.Until(() => source.TextMessageReceived -= heard);
    }
}
