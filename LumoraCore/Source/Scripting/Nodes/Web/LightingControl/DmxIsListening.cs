// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Components.Network;
using Lumora.Script;

namespace Lumora.Core.Scripting;

// synced state, same on every machine. only the handling user's machine holds the port open
[Node("Network/DMX/Is Listening", Capability.Web, Description = "Whether a receiver has its port open on its handling user's machine, what went wrong if it could not, and the address it last heard from.",
    Keywords = "art-net, artnet, sacn, e1.31, dmx, receiver, port, light, lighting")]
public sealed class DmxIsListening : ReadNode
{
    [return: Port("listening")]
    public static bool Run(DmxReceiver? receiver, out string error, out string lastSender)
    {
        error = receiver?.ConnectionError.Value ?? string.Empty;
        lastSender = receiver?.LastSender.Value ?? string.Empty;
        return receiver?.IsListening.Value == true;
    }
}
