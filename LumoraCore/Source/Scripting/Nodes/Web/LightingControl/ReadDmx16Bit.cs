// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Lumora.Core.Components.Network;
using Lumora.Core.Networking.Dmx;
using Lumora.Script;

namespace Lumora.Core.Scripting;

// the frame only exists on the handling machine, reads not found anywhere else
[Node("Network/DMX/Read 16-Bit", Capability.Web, Description = "Two channels of a receiver's universe as one fine value, a number 0 to 65535 and a level 0 to 1. Coarse then fine, or fine first. Found is false until this machine, handling the receiver, has heard a frame.",
    Keywords = "art-net, artnet, sacn, e1.31, dmx, light, lighting, fixture, coarse, fine, 16 bit, pan, tilt")]
public sealed class ReadDmx16Bit : ReadNode
{
    [return: Port("value")]
    public static int Run(DmxReceiver? receiver, out float level, out bool found, int channel = 1, bool fineFirst = false)
    {
        level = 0f;
        Span<byte> bytes = stackalloc byte[2];
        found = receiver != null && receiver.TryReadRun(channel, bytes);
        if (!found)
            return 0;
        int value = DmxMapping.ReadFine(bytes, fineFirst);
        level = value / (float)DmxMapping.MaxFine;
        return value;
    }
}
