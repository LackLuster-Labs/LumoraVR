// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Lumora.Core.Components.Network;
using Lumora.Core.Networking.Dmx;
using Lumora.Script;

namespace Lumora.Core.Scripting;

// sent as start code 0xDD a bit under once a second, under the sender's own approval
[Node("Network/sACN/Set Channel Priorities", Capability.Web, Description = "Gives channels their own priority from a list, 0 to 200, starting at a channel, in place of the sender's one priority. Zero leaves a channel to other sources. Fails unless this machine handles the sender.",
    Keywords = "sacn, e1.31, dmx, light, lighting, priority, per address, per channel, 0xdd, dd")]
public sealed class SetSacnChannelPriorities : ActionNode
{
    public static void Run(ScriptContext ctx, SacnSender? sender, [Default(1)] int startChannel, ScriptList<int>? priorities)
    {
        if (sender == null)
        {
            ctx.Fail("no sACN sender");
            return;
        }
        if (priorities == null)
        {
            ctx.Fail("no list of priorities");
            return;
        }
        if (priorities.Count > DmxRules.ChannelCount)
        {
            ctx.Fail($"{priorities.Count} priorities do not fit in {DmxRules.ChannelCount}");
            return;
        }
        Span<byte> bytes = stackalloc byte[priorities.Count];
        for (int i = 0; i < bytes.Length; i++)
            bytes[i] = DmxMapping.ToByte(priorities.Items[i]);
        if (sender.SetChannelPriorities(startChannel, bytes) is { } why)
            ctx.Fail(why);
    }
}
