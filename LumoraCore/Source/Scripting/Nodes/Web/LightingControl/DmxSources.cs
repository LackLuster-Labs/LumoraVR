// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Components.Network;
using Lumora.Script;

namespace Lumora.Core.Scripting;

// handling machine only, like the frame
[Node("Network/DMX/Sources", Capability.Web, Description = "How many sources a receiver is hearing, and how long since any was heard, -1 if none ever was. What it lost last, and whether that source said it was stopping rather than going quiet.",
    Keywords = "art-net, artnet, sacn, e1.31, dmx, light, lighting, fixture, silence, signal, loss, timeout, stream, terminated, merge")]
public sealed class DmxSources : ReadNode
{
    [return: Port("count")]
    public static int Run(DmxReceiver? receiver, out float secondsSinceHeard, out string lastLost, out bool lastLostStopped)
    {
        secondsSinceHeard = -1f;
        lastLost = string.Empty;
        lastLostStopped = false;
        if (receiver == null)
            return 0;
        receiver.ReadSources(out int count, out double seconds);
        secondsSinceHeard = (float)seconds;
        lastLost = receiver.LastLostAddress;
        lastLostStopped = receiver.LastLostStopped;
        return count;
    }
}
