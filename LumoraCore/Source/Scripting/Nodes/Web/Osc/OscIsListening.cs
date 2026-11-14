// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Components.Network;
using Lumora.Script;

namespace Lumora.Core.Scripting;

// synced receiver state, same on every machine, only the handling user's machine holds the port open
[Node("Network/OSC/Is Listening", Capability.Web, Description = "Whether a receiver has its port open on its handling user's machine, and what went wrong if it could not.",
    Keywords = "osc, udp, receiver, port, open")]
public sealed class OscIsListening : ReadNode
{
    [return: Port("listening")]
    public static bool Run(OscReceiver? receiver, out string error)
    {
        error = receiver?.ConnectionError.Value ?? string.Empty;
        return receiver?.IsListening.Value == true;
    }
}
