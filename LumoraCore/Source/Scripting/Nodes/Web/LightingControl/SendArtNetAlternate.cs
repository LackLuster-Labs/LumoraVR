// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Lumora.Core.Components.Network;
using Lumora.Core.Networking.Dmx;
using Lumora.Script;

namespace Lumora.Core.Scripting;

// rides the send approval, same as levels. only to the sender's device
[Node("Network/Art-Net/Send Alternate Start Code", Capability.Web, Description = "Sends values under a DMX START code other than zero, 1 to 255 and not RDM's 204: what such a code means is its maker's. The list holds 1 to 512 numbers. 20 a second at most. Fails unless this machine handles the sender.",
    Keywords = "artnet, dmx, light, lighting, artnzs, nzs, start code, alternate")]
public sealed class SendArtNetAlternate : ActionNode
{
    public static void Run(ScriptContext ctx, ArtNetSender? sender, int startCode, ScriptList<int>? values)
    {
        if (sender == null)
        {
            ctx.Fail("no Art-Net sender");
            return;
        }
        if (values == null)
        {
            ctx.Fail("no list of values");
            return;
        }
        if (values.Count > DmxRules.ChannelCount)
        {
            ctx.Fail($"{values.Count} values do not fit in {DmxRules.ChannelCount}");
            return;
        }
        Span<byte> bytes = stackalloc byte[values.Count];
        for (int i = 0; i < bytes.Length; i++)
            bytes[i] = DmxMapping.ToByte(values.Items[i]);
        if (sender.SendAlternateStartCode(startCode, bytes) is { } why)
            ctx.Fail(why);
    }
}
