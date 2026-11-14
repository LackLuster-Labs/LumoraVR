// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Lumora.Core.Components.Network;
using Lumora.Core.Math;
using Lumora.Core.Networking.Dmx;
using Lumora.Script;

namespace Lumora.Core.Scripting;

[Node("Network/DMX/Read Color", Capability.Web, Description = "A run of a receiver's channels as a colour, Order saying what each channel is: RGB, GRB, RGBW, RGBA. White adds back into red, green and blue. Found is false until this machine, handling the receiver, has heard a frame.",
    Keywords = "art-net, artnet, sacn, e1.31, dmx, light, lighting, fixture, colour, rgb, rgbw, rgba, grb")]
public sealed class ReadDmxColor : ReadNode
{
    [return: Port("value")]
    public static color Run(DmxReceiver? receiver, out bool found, int channel = 1, string? order = DmxColorOrder.Rgb)
    {
        found = false;
        if (receiver == null || !DmxColorOrder.IsValid(order))
            return default;
        Span<byte> bytes = stackalloc byte[order!.Length];
        if (!receiver.TryReadRun(channel, bytes))
            return default;
        found = true;
        return DmxColorOrder.Decode(bytes, order);
    }
}
