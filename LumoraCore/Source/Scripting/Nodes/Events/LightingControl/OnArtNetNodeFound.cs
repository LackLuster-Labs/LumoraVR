// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Lumora.Core.Components.Network;
using Lumora.Script;

namespace Lumora.Core.Scripting;

// only fires on the polling machine, 20/s max
[Node("Network/Art-Net/On Node Found", Description = "A device answered for the first time, on the sender bound as its source, while that sender keeps polling. Its name is its own word.",
    Keywords = "artnet, dmx, light, lighting, poll, discover, device, disconnect")]
[SourcedEvent("artNetSender")]
public sealed class OnArtNetNodeFound : EventNode<ArtNetNodeChanged>
{
    public static void Listen(EventHearing<ArtNetNodeChanged> hearing)
    {
        if (hearing.Source is not ArtNetSender { IsDestroyed: false } sender)
            return;
        Action<string, string, int> changed = (address, name, bind) => hearing.Raise(new ArtNetNodeChanged(address, name, bind));
        sender.NodeFound += changed;
        hearing.Until(() => sender.NodeFound -= changed);
    }
}
