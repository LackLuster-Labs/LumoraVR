// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Lumora.Core.Components.Network;
using Lumora.Script;

namespace Lumora.Core.Scripting;

[Node("Network/DMX/Read Sender Channels", Capability.Web, Description = "What a sender holds now over a run of channels, sent yet or not, as a list of numbers 0 to 255. Empty and not found when the run does not fit in 512, or on any machine but the one handling the sender.",
    Keywords = "art-net, artnet, sacn, e1.31, dmx, light, lighting, fixture, range, list, read back")]
public sealed class ReadDmxSenderChannels : ReadNode
{
    [return: Port("values")]
    public static ScriptList<int> Run(ScriptContext ctx, DmxSender? sender, out bool found, int startChannel = 1, int count = 1)
    {
        var values = new ScriptList<int>(ctx.Collections);
        found = false;
        if (sender == null || !Networking.Dmx.DmxRules.IsRun(startChannel, count))
            return values;
        Span<byte> run = stackalloc byte[count];
        found = sender.TryReadBack(startChannel, run);
        if (!found)
            return values;
        foreach (byte value in run)
            values.Add(value);
        return values;
    }
}
