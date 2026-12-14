// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Lumora.Core.Components.Network;
using Lumora.Script;

namespace Lumora.Core.Scripting;

// only triggers for all makers with a protocol-defined key, or ones naming our own code
// Fires gets no payload, the one being raised is stashed here. raise and Fires run back to back on the world thread
[Node("Network/Art-Net/On Trigger", Description = "A trigger arrived on the receiver bound as its source. Only those for every maker with a key the protocol defines, or naming this product. Key -1 takes any. 20 a second at most. Who sent it is anyone on the local network.",
    Keywords = "artnet, dmx, light, lighting, trigger, macro, key, show, soft key, oem")]
[SourcedEvent("artNetReceiver")]
public sealed class OnArtNetTrigger : EventNode<ArtNetTriggerHeard>
{
    private static ArtNetTriggerHeard _raising;

    public static bool Fires(int key = -1) => key < 0 || _raising.Key == key;

    public static void Listen(EventHearing<ArtNetTriggerHeard> hearing)
    {
        if (hearing.Source is not ArtNetReceiver { IsDestroyed: false } receiver)
            return;
        Action<int, int, int, string> heard = (key, subKey, maker, from) => hearing.Raise(() =>
        {
            _raising = new ArtNetTriggerHeard(key, subKey, maker, from);
            return _raising;
        });
        receiver.TriggerHeard += heard;
        hearing.Until(() => receiver.TriggerHeard -= heard);
    }
}
