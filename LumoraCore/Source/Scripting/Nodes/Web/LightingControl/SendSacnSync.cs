// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Components.Network;
using Lumora.Script;

namespace Lumora.Core.Scripting;

[Node("Network/sACN/Send Sync", Capability.Web, Description = "Lets go of every sender in this world set to Hold For Sync on the same Sync Universe, then tells receivers to apply them all at once. Fails unless this machine handles the sender.",
    Keywords = "sacn, e1.31, dmx, light, lighting, synchronize, universe sync, tearing, universes")]
public sealed class SendSacnSync : ActionNode
{
    public static void Run(ScriptContext ctx, SacnSender? sender)
    {
        if (sender == null)
        {
            ctx.Fail("no sACN sender");
            return;
        }
        if (sender.RequestSync() is { } why)
            ctx.Fail(why);
    }
}
