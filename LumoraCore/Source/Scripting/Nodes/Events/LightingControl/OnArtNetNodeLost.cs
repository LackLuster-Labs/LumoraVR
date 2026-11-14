// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Lumora.Core.Components.Network;
using Lumora.Script;

namespace Lumora.Core.Scripting;

// only fires on the polling machine, 20/s max
[Node("Network/Art-Net/On Node Lost", Description = "A known device has not answered two polls in a row, 6.5 to 9 seconds of silence, on the sender bound as its source while it keeps polling.",
    Keywords = "artnet, dmx, light, lighting, poll, discover, device, disconnect")]
[SourcedEvent("artNetSender")]
public sealed class OnArtNetNodeLost : EventNode<ArtNetNodeChanged>
{
    public static void Listen(EventHearing<ArtNetNodeChanged> hearing)
    {
        if (hearing.Source is not ArtNetSender { IsDestroyed: false } sender)
            return;
        Action<string, string, int> changed = (address, name, bind) => hearing.Raise(new ArtNetNodeChanged(address, name, bind));
        sender.NodeLost += changed;
        hearing.Until(() => sender.NodeLost -= changed);
    }
}
