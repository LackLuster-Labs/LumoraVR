// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Lumora.Core.Components.Network;
using Lumora.Core.Networking.Osc;
using Lumora.Script;

namespace Lumora.Core.Scripting;

// only the handling user's machine holds the port so it only fires there
// Fires gets no payload, the message being raised is stashed here. raise and Fires run back to back on the world thread
[Node("Network/OSC/On Message", Description = "A message arrived on the receiver bound as its source. Filter keeps one path, and takes OSC patterns such as /fader/* or /fader/[1-4]. At most 64 messages a frame.",
    Keywords = "osc, udp, receive, listen, midi, lighting")]
[SourcedEvent("oscReceiver")]
public sealed class OnOscMessage : EventNode<OscMessageHeard>
{
    private static OscMessage? _raising;

    public static bool Fires(string? filter = "")
        => string.IsNullOrEmpty(filter) || (_raising is { } message && OscAddress.Matches(filter, message.Address));

    public static void Listen(EventHearing<OscMessageHeard> hearing)
    {
        if (hearing.Source is not OscReceiver { IsDestroyed: false } receiver)
            return;
        Action<OscMessage> arrived = message => hearing.Raise(() =>
        {
            _raising = message;
            return new OscMessageHeard(message, message.Address, message.Count);
        });
        receiver.MessageArrived += arrived;
        hearing.Until(() => receiver.MessageArrived -= arrived);
    }
}
