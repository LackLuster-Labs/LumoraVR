// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Lumora.Core.Components.Network;
using Lumora.Script;

namespace Lumora.Core.Scripting;

// only the handling user's machine holds the port so it only fires there
// Fires gets no payload, the change being raised is stashed here. raise and Fires run back to back on the world thread
[Node("Network/DMX/On Universe Changed", Description = "A channel moved on the receiver bound as its source. Filter by a range of channels. Fires no more often than the receiver's Change Events Per Second, 44 at most; a change that has to wait still fires.",
    Keywords = "art-net, artnet, sacn, e1.31, dmx, receive, listen, light, lighting")]
[SourcedEvent("dmxReceiver")]
public sealed class OnDmxUniverseChanged : EventNode<DmxUniverseChanged>
{
    private static DmxUniverseChanged _raising;

    public static bool Fires(int firstChannel = 1, int lastChannel = 512)
        => _raising.FirstChannel <= lastChannel && _raising.LastChannel >= firstChannel;

    public static void Listen(EventHearing<DmxUniverseChanged> hearing)
    {
        if (hearing.Source is not DmxReceiver { IsDestroyed: false } receiver)
            return;
        Action<int, int> changed = (first, last) =>
        {
            int universe = receiver.Universe.Value;
            hearing.Raise(() =>
            {
                _raising = new DmxUniverseChanged(universe, first, last);
                return _raising;
            });
        };
        receiver.UniverseChanged += changed;
        hearing.Until(() => receiver.UniverseChanged -= changed);
    }
}
