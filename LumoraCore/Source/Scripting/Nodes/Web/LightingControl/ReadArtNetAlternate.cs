// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Lumora.Core.Components.Network;
using Lumora.Core.Networking.Dmx;
using Lumora.Script;

namespace Lumora.Core.Scripting;

[Node("Network/Art-Net/Read Alternate Start Code", Capability.Web, Description = "The latest values a receiver heard under a START code other than zero, the code, and who sent them. Found is false until this machine, handling the receiver, has heard one.",
    Keywords = "artnet, dmx, light, lighting, artnzs, nzs, start code, alternate")]
public sealed class ReadArtNetAlternate : ReadNode
{
    [return: Port("values")]
    public static ScriptList<int> Run(ScriptContext ctx, ArtNetReceiver? receiver, out int startCode, out bool found, out string from)
    {
        var values = new ScriptList<int>(ctx.Collections);
        startCode = 0;
        from = string.Empty;
        Span<byte> run = stackalloc byte[DmxRules.ChannelCount];
        int length = 0;
        found = receiver != null && receiver.TryReadAlternate(run, out startCode, out length, out from);
        if (!found)
            return values;
        for (int i = 0; i < length; i++)
            values.Add(run[i]);
        return values;
    }
}
