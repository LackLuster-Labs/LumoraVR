// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Components.Network;
using Lumora.Core.Networking.Dmx;
using Lumora.Script;

namespace Lumora.Core.Scripting;

// only on request, a sender stopping still leaves the rig as it was
[Node("Network/DMX/Fill Channels", Capability.Web, Description = "Sets every channel from first to last to one value. A number counts 0 to 255, a float runs 0 to 1. Left unwired it zeroes all 512 channels. Fails unless this machine handles the sender.",
    Keywords = "art-net, artnet, sacn, e1.31, dmx, light, lighting, fixture, range, set all, universe, blackout, zero, reset, off")]
[FormerName("ClearDmxUniverse")]
public sealed class FillDmxChannels : ActionNode
{
    public static void Run(ScriptContext ctx, DmxSender? sender, [Default(1)] int firstChannel, int value, int lastChannel = DmxRules.ChannelCount) => Fill(ctx, sender, firstChannel, lastChannel, DmxMapping.ToByte(value));

    public static void Run(ScriptContext ctx, DmxSender? sender, [Default(1)] int firstChannel, float value, int lastChannel = DmxRules.ChannelCount) => Fill(ctx, sender, firstChannel, lastChannel, DmxMapping.ToByte(value));

    private static void Fill(ScriptContext ctx, DmxSender? sender, int first, int last, byte value)
    {
        if (sender == null)
        {
            ctx.Fail("no DMX sender");
            return;
        }
        if (sender.FillChannels(first, last, value) is { } why)
            ctx.Fail(why);
    }
}
