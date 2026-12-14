// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Lumora.Core.Components.Network;
using Lumora.Script;

namespace Lumora.Core.Scripting;

// only the handling user's machine holds the port so it only fires there. paced, 20/s max
[Node("Network/DMX/On Source Lost", Description = "A source stopped feeding the receiver bound as its source: after 10 seconds of silence on Art-Net, 2.5 on sACN, or at once when it says it stopped. Stopped tells the two apart.",
    Keywords = "art-net, artnet, sacn, e1.31, dmx, light, lighting, fixture, silence, signal, loss, timeout, stream, terminated")]
[SourcedEvent("dmxReceiver")]
public sealed class OnDmxSourceLost : EventNode<DmxSourceLost>
{
    public static void Listen(EventHearing<DmxSourceLost> hearing)
    {
        if (hearing.Source is not DmxReceiver { IsDestroyed: false } receiver)
            return;
        Action<string, string, bool> lost = (address, name, stopped) => hearing.Raise(new DmxSourceLost(address, name, stopped));
        receiver.SourceLost += lost;
        hearing.Until(() => receiver.SourceLost -= lost);
    }
}
