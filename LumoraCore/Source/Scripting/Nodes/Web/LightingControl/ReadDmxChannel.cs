// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Components.Network;
using Lumora.Script;

namespace Lumora.Core.Scripting;

// the frame only exists on the handling machine, reads not found anywhere else. Dmx Value is what syncs
[Node("Network/DMX/Read Channel", Capability.Web, Description = "One channel of a receiver's universe, 1 to 512, as a number 0 to 255 and a level 0 to 1. Found is false until this machine, handling the receiver, has heard a frame.",
    Keywords = "art-net, artnet, sacn, e1.31, dmx, light, lighting, fixture")]
public sealed class ReadDmxChannel : ReadNode
{
    [return: Port("value")]
    public static int Run(DmxReceiver? receiver, out float level, out bool found, int channel = 1)
    {
        level = 0f;
        found = false;
        if (receiver == null || !receiver.TryRead(channel, out byte value))
            return 0;
        found = true;
        level = value / 255f;
        return value;
    }
}
