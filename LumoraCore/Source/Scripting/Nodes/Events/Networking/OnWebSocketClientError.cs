// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Lumora.Core.Components.Network;
using Lumora.Script;

namespace Lumora.Core.Scripting;

[Node("Network/WebSockets/On Client Error", Description = "The websocket client bound as its source could not connect, was refused, or lost its connection badly.",
    Keywords = "ws, socket, failed, denied")]
[SourcedEvent("websocketClient")]
public sealed class OnWebSocketClientError : EventNode<ClientError>
{
    public static void Listen(EventHearing<ClientError> hearing)
    {
        if (hearing.Source is not WebSocketClient { IsDestroyed: false } source)
            return;
        Action<WebSocketClient, string> heard = (client, error) => hearing.Raise(new ClientError(client, error));
        source.Error += heard;
        hearing.Until(() => source.Error -= heard);
    }
}
