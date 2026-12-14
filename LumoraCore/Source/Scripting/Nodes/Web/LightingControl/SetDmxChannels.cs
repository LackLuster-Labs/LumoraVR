// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Lumora.Core.Components.Network;
using Lumora.Core.Networking.Dmx;
using Lumora.Script;

namespace Lumora.Core.Scripting;

[Node("Network/DMX/Set Channels", Capability.Web, Description = "Sets a run of channels from a list, starting at a channel. Numbers count 0 to 255, floats run 0 to 1. A run past channel 512 fails and sets nothing.",
    Keywords = "art-net, artnet, sacn, e1.31, dmx, light, lighting, fixture, universe")]
public sealed class SetDmxChannels : ActionNode
{
    public static void Run(ScriptContext ctx, DmxSender? sender, [Default(1)] int startChannel, ScriptList<int>? values)
        => Set(ctx, sender, startChannel, values?.Items, static value => DmxMapping.ToByte(value));

    public static void Run(ScriptContext ctx, DmxSender? sender, [Default(1)] int startChannel, ScriptList<float>? values)
        => Set(ctx, sender, startChannel, values?.Items, static value => DmxMapping.ToByte(value));

    private static void Set<T>(ScriptContext ctx, DmxSender? sender, int startChannel, IReadOnlyList<T>? values, Func<T, byte> toByte)
    {
        if (sender == null)
        {
            ctx.Fail("no DMX sender");
            return;
        }
        if (values == null)
        {
            ctx.Fail("no list of values");
            return;
        }
        if (values.Count > DmxRules.ChannelCount)
        {
            ctx.Fail($"{values.Count} values do not fit in {DmxRules.ChannelCount} channels");
            return;
        }
        Span<byte> bytes = stackalloc byte[values.Count];
        for (int i = 0; i < bytes.Length; i++)
            bytes[i] = toByte(values[i]);
        if (sender.SetChannels(startChannel, bytes) is { } why)
            ctx.Fail(why);
    }
}
