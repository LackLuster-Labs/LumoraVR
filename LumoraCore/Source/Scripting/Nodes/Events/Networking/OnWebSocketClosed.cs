// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Script;

namespace Lumora.Core.Scripting;

[Node("Network/WebSockets/On WebSocket Closed", Description = "A websocket opened by nodes on this object closed, once, whichever side closed it.")]
public sealed class OnWebSocketClosed : EventNode<SocketClosed>
{
}
