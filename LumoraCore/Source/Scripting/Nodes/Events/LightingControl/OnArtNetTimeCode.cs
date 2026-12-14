// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Lumora.Core.Components.Network;
using Lumora.Core.Networking.ArtNet;
using Lumora.Script;

namespace Lumora.Core.Scripting;

// Fires gets no payload, the one being raised is stashed here. raise and Fires run back to back on the world thread
[Node("Network/Art-Net/On Time Code", Description = "A time code arrived on the receiver bound as its source. Stream -1 takes any. The latest only, 44 a second at most.",
    Keywords = "artnet, dmx, light, lighting, timecode, smpte, ebu, film, drop frame, clock")]
[SourcedEvent("artNetReceiver")]
public sealed class OnArtNetTimeCode : EventNode<ArtNetTimeCodeHeard>
{
    private static ArtNetTimeCodeHeard _raising;

    public static bool Fires(int stream = -1) => stream < 0 || _raising.Stream == stream;

    public static void Listen(EventHearing<ArtNetTimeCodeHeard> hearing)
    {
        if (hearing.Source is not ArtNetReceiver { IsDestroyed: false } receiver)
            return;
        Action<ArtNetTimeCode, string> heard = (code, from) => hearing.Raise(() =>
        {
            _raising = new ArtNetTimeCodeHeard(code.Hours, code.Minutes, code.Seconds, code.Frames, code.Type, code.Stream, from);
            return _raising;
        });
        receiver.TimeCodeHeard += heard;
        hearing.Until(() => receiver.TimeCodeHeard -= heard);
    }
}
