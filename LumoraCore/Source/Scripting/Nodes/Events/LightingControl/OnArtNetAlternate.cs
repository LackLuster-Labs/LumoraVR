// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Lumora.Core.Components.Network;
using Lumora.Script;

namespace Lumora.Core.Scripting;

// Fires gets no payload, the one being raised is stashed here. raise and Fires run back to back on the world thread
[Node("Network/Art-Net/On Alternate Start Code", Description = "Values under a START code other than zero arrived for the universe of the receiver bound as its source. Read Alternate Start Code has them. Code -1 takes any. The latest only, 44 a second at most.",
    Keywords = "artnet, dmx, light, lighting, artnzs, nzs, start code, alternate")]
[SourcedEvent("artNetReceiver")]
public sealed class OnArtNetAlternate : EventNode<ArtNetAlternateHeard>
{
    private static ArtNetAlternateHeard _raising;

    public static bool Fires(int startCode = -1) => startCode < 0 || _raising.StartCode == startCode;

    public static void Listen(EventHearing<ArtNetAlternateHeard> hearing)
    {
        if (hearing.Source is not ArtNetReceiver { IsDestroyed: false } receiver)
            return;
        Action<int, int, string> heard = (startCode, count, from) => hearing.Raise(() =>
        {
            _raising = new ArtNetAlternateHeard(startCode, count, from);
            return _raising;
        });
        receiver.AlternateHeard += heard;
        hearing.Until(() => receiver.AlternateHeard -= heard);
    }
}
