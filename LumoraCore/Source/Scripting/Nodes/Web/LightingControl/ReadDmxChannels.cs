// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Lumora.Core.Components.Network;
using Lumora.Script;

namespace Lumora.Core.Scripting;

[Node("Network/DMX/Read Channels", Capability.Web, Description = "A run of a receiver's channels as a list of numbers 0 to 255, first channel first; count 512 from channel 1 reads the whole universe. Empty and not found when the run does not fit in 512, or until this machine, handling the receiver, has heard a frame.",
    Keywords = "art-net, artnet, sacn, e1.31, dmx, light, lighting, fixture, range, list, channels")]
[FormerName("ReadDmxUniverse", Values = "count=512")]
public sealed class ReadDmxChannels : ReadNode
{
    [return: Port("values")]
    public static ScriptList<int> Run(ScriptContext ctx, DmxReceiver? receiver, out bool found, int startChannel = 1, int count = 1)
    {
        var values = new ScriptList<int>(ctx.Collections);
        found = false;
        if (receiver == null || !Networking.Dmx.DmxRules.IsRun(startChannel, count))
            return values;
        Span<byte> run = stackalloc byte[count];
        found = receiver.TryReadRun(startChannel, run);
        if (!found)
            return values;
        foreach (byte value in run)
            values.Add(value);
        return values;
    }
}
