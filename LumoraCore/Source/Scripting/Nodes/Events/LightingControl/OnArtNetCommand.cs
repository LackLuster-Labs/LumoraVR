// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Lumora.Core.Components.Network;
using Lumora.Script;

namespace Lumora.Core.Scripting;

[Node("Network/Art-Net/On Command", Description = "A text command arrived on the receiver bound as its source. Printable text, 511 characters at most, from anyone on the local network. 10 a second at most.",
    Keywords = "artnet, dmx, light, lighting, command, artcommand, text")]
[SourcedEvent("artNetReceiver")]
public sealed class OnArtNetCommand : EventNode<ArtNetCommandHeard>
{
    public static void Listen(EventHearing<ArtNetCommandHeard> hearing)
    {
        if (hearing.Source is not ArtNetReceiver { IsDestroyed: false } receiver)
            return;
        Action<string, int, string> heard = (text, maker, from) => hearing.Raise(new ArtNetCommandHeard(text, maker, from));
        receiver.CommandHeard += heard;
        hearing.Until(() => receiver.CommandHeard -= heard);
    }
}
