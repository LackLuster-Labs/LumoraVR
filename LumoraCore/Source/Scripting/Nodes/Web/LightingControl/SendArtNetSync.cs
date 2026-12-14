// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Components.Network;
using Lumora.Script;

namespace Lumora.Core.Scripting;

// broadcast, so the user gets asked first. that answer arrives late, a refusal only shows on the next send
[Node("Network/Art-Net/Send Sync", Capability.Web, Description = "Lets go of every sender in this world set to Hold For Sync, then tells devices to apply them all at once, so a big rig does not tear across universes. A broadcast, so its user is asked first. Fails unless this machine handles the sender.",
    Keywords = "artnet, dmx, light, lighting, artsync, synchronize, tearing, universes")]
public sealed class SendArtNetSync : ActionNode
{
    public static void Run(ScriptContext ctx, ArtNetSender? sender)
    {
        if (sender == null)
        {
            ctx.Fail("no Art-Net sender");
            return;
        }
        if (sender.RequestSync() is { } why)
            ctx.Fail(why);
    }
}
