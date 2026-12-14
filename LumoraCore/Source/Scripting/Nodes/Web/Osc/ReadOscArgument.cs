// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Components.Network;
using Lumora.Core.Networking.Osc;
using Lumora.Script;

namespace Lumora.Core.Scripting;

// only an argument of the exact type reads, a float wont read as an int. symbol reads as text, Null as the default
// a wired message wins over the path, graphs saved before the path rely on it. path is one exact address, no pattern
// received data only exists on the handling machine, reads not found elsewhere. Osc Value is what syncs
[Node("Network/OSC/Read Argument", Capability.Web, Description = "One argument as the selected type, from the wired message, else the last message at Path on Receiver. Found is false until one arrives, away from the machine handling the receiver, or when it holds another type.",
    Keywords = "osc, udp, value, parameter, path, address, latest, last")]
public sealed class ReadOscArgument<T> : ReadNode
{
    [return: Port("value")]
    public static T Run(OscMessage? message, int index, out bool found, OscReceiver? receiver = null, string? path = "")
    {
        found = false;
        message ??= receiver?.LastAt(path);
        if (message == null || (uint)index >= (uint)message.Count || !message.Arguments[index].TryGet<T>(out var value))
            return default!;
        found = true;
        return value;
    }
}
