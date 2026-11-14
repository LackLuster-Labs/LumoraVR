// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Lumora.Core.Components.Network;
using Lumora.Core.Math;
using Lumora.Core.Networking.Dmx;
using Lumora.Script;

namespace Lumora.Core.Scripting;

// no channel goes past full. a plain colour past 1 clamps per channel like any level
// a bright colour gets scaled down as a whole first so the hue holds
[Node("Network/DMX/Set Color", Capability.Web, Description = "Sets a run of channels from a colour. Order says what each channel is, one letter a channel: RGB, GRB, RGBW, RGBA. W takes what red, green and blue share, A takes alpha. Fails unless this machine handles the sender.",
    Keywords = "art-net, artnet, sacn, e1.31, dmx, light, lighting, fixture, colour, rgb, rgbw, rgba, grb")]
public sealed class SetDmxColor : ActionNode
{
    public static void Run(ScriptContext ctx, DmxSender? sender, [Default(1)] int channel, color value, string? order = DmxColorOrder.Rgb) => Set(ctx, sender, channel, value, order);

    public static void Run(ScriptContext ctx, DmxSender? sender, [Default(1)] int channel, colorHDR value, string? order = DmxColorOrder.Rgb) => Set(ctx, sender, channel, DmxColorOrder.FromHdr(value), order);

    private static void Set(ScriptContext ctx, DmxSender? sender, int channel, in color value, string? order)
    {
        if (sender == null)
        {
            ctx.Fail("no DMX sender");
            return;
        }
        if (!DmxColorOrder.IsValid(order))
        {
            ctx.Fail($"{order} is not a channel order: the letters R, G, B, W and A, each once at most");
            return;
        }
        Span<byte> bytes = stackalloc byte[DmxColorOrder.MaxLength];
        DmxColorOrder.Encode(value, order!, bytes);
        if (sender.SetChannels(channel, bytes.Slice(0, order!.Length)) is { } why)
            ctx.Fail(why);
    }
}
