// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Threading.Tasks;
using Lumora.Core.Components.Network;
using Lumora.Core.Networking.ArtNet;
using Lumora.Core.Networking.Web;
using Lumora.Script;

namespace Lumora.Core.Scripting;

// presses keys on the device, more than setting levels, so it needs its own approval per device
// unicast only, a broadcast hits every device on the network and one approval covers one
[Node("Network/Art-Net/Send Command", Capability.Web, Description = "Sends a text command to the sender's device, as Name=Value& pairs. Maker 65535 is the protocol's own commands. Plain text, 511 characters at most. Its own yes. 4 a second at most.",
    Keywords = "artnet, dmx, light, lighting, command, artcommand, text, swouttext, swintext")]
[Answers("sent", "failed", "denied")]
public sealed class SendArtNetCommand : AwaitNode<ArtNetSent>
{
    public static void Start(AwaitTicket<ArtNetSent> ticket, ArtNetSender? sender, string? text, int maker = ArtNetProtocol.AnyMaker)
    {
        if (sender == null)
        {
            ticket.Answer("failed", new ArtNetSent("No Art-Net sender"));
            return;
        }
        sender.SendCommandAsync(maker, text, ticket.Cancelled).ContinueWith(done =>
        {
            if (ticket.Cancelled.IsCancellationRequested)
            {
                ticket.Abandon();
                return;
            }
            var result = done.IsCompletedSuccessfully ? done.Result : ArtNetSendAnswer.Failed("The packet could not be sent");
            string exit = result.Outcome switch
            {
                WebOutcome.Response => "sent",
                WebOutcome.Denied => "denied",
                _ => "failed",
            };
            ticket.Answer(exit, new ArtNetSent(result.Error));
        }, TaskScheduler.Default);
    }
}
