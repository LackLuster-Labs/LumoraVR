// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Components.Network;
using Lumora.Core.Networking.Dmx;
using Lumora.Script;

namespace Lumora.Core.Scripting;

// fails on every machine but the handling users, the graph runs everywhere but the channels live in one place
[Node("Network/DMX/Set Channel", Capability.Web, Description = "Sets one channel of a sender's universe, 1 to 512. A number counts 0 to 255, a float runs 0 to 1. Goes out at the sender's pace. Fails unless this machine handles the sender.",
    Keywords = "art-net, artnet, sacn, e1.31, dmx, light, lighting, fixture")]
public sealed class SetDmxChannel : ActionNode
{
    public static void Run(ScriptContext ctx, DmxSender? sender, [Default(1)] int channel, int value) => Set(ctx, sender, channel, DmxMapping.ToByte(value));

    public static void Run(ScriptContext ctx, DmxSender? sender, [Default(1)] int channel, float value) => Set(ctx, sender, channel, DmxMapping.ToByte(value));

    private static void Set(ScriptContext ctx, DmxSender? sender, int channel, byte value)
    {
        if (sender == null)
        {
            ctx.Fail("no DMX sender");
            return;
        }
        if (sender.SetChannel(channel, value) is { } why)
            ctx.Fail(why);
    }
}
