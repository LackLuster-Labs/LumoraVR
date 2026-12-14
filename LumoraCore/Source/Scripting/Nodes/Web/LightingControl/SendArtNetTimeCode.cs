// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Components.Network;
using Lumora.Core.Networking.ArtNet;
using Lumora.Script;

namespace Lumora.Core.Scripting;

// rides the send approval, a clock is no riskier than levels. only to the sender's device, never broadcast
[Node("Network/Art-Net/Send Time Code", Capability.Web, Description = "Sends a time to the sender's device. Type: 0 film at 24 frames, 1 EBU at 25, 2 drop frame at 29.97, 3 SMPTE at 30. Stream 0 is the master. 30 a second at most. Fails unless this machine handles the sender.",
    Keywords = "artnet, dmx, light, lighting, timecode, smpte, ebu, film, drop frame, clock")]
public sealed class SendArtNetTimeCode : ActionNode
{
    public static void Run(ScriptContext ctx, ArtNetSender? sender, int hours, int minutes, int seconds, int frames, int type = 3, int stream = 0)
    {
        if (sender == null)
        {
            ctx.Fail("no Art-Net sender");
            return;
        }
        if (sender.SendTimeCode(new ArtNetTimeCode(hours, minutes, seconds, frames, type, stream)) is { } why)
            ctx.Fail(why);
    }
}
