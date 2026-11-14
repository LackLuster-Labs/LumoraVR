// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Lumora.Core.Components.Network;
using Lumora.Core.Networking.Dmx;
using Lumora.Script;

namespace Lumora.Core.Scripting;

// fails on every machine but the handling users, the graph runs everywhere but the channels live in one place
[Node("Network/DMX/Set 16-Bit", Capability.Web, Description = "Sets two channels as one fine value: a number counts 0 to 65535, a float runs 0 to 1. Coarse then fine, or fine first for a fixture that wants it that way. Fails unless this machine handles the sender.",
    Keywords = "art-net, artnet, sacn, e1.31, dmx, light, lighting, fixture, coarse, fine, 16 bit, pan, tilt")]
public sealed class SetDmx16Bit : ActionNode
{
    public static void Run(ScriptContext ctx, DmxSender? sender, [Default(1)] int channel, int value, bool fineFirst = false)
    {
        Span<byte> bytes = stackalloc byte[2];
        DmxMapping.WriteFine(value, fineFirst, bytes);
        Set(ctx, sender, channel, bytes);
    }

    public static void Run(ScriptContext ctx, DmxSender? sender, [Default(1)] int channel, float value, bool fineFirst = false)
    {
        Span<byte> bytes = stackalloc byte[2];
        DmxMapping.WriteFine(value, fineFirst, bytes);
        Set(ctx, sender, channel, bytes);
    }

    private static void Set(ScriptContext ctx, DmxSender? sender, int channel, ReadOnlySpan<byte> bytes)
    {
        if (sender == null)
        {
            ctx.Fail("no DMX sender");
            return;
        }
        if (sender.SetChannels(channel, bytes) is { } why)
            ctx.Fail(why);
    }
}
