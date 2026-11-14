// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Components.Network;
using Lumora.Script;

namespace Lumora.Core.Scripting;

// synced state, same on every machine. only the handling user's machine holds the socket
[Node("Network/DMX/Is Sending", Capability.Web, Description = "Whether a sender has its socket open on its handling user's machine, and what went wrong if it could not.",
    Keywords = "art-net, artnet, sacn, e1.31, dmx, sender, light, lighting")]
public sealed class DmxIsSending : ReadNode
{
    [return: Port("sending")]
    public static bool Run(DmxSender? sender, out string error)
    {
        error = sender?.ConnectionError.Value ?? string.Empty;
        return sender?.IsSending.Value == true;
    }
}
