// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Threading.Tasks;
using Lumora.Core.Components.Network;
using Lumora.Core.Networking.ArtNet;
using Lumora.Core.Networking.Web;
using Lumora.Script;

namespace Lumora.Core.Scripting;

// fixture reads use GET requests only - xlinka
[Node("Network/Art-Net/Read Fixture", Capability.Web, Description = "Asks an RDM fixture, by the id List Fixtures gave, for its label, its model and its maker. Read only. Blank address means the sender's device. On the same yes as List Fixtures.",
    Keywords = "artnet, dmx, light, lighting, rdm, get, uid, device label, model, manufacturer")]
[Answers("found", "failed", "denied")]
public sealed class ReadArtNetFixture : AwaitNode<ArtNetFixtureRead>
{
    public static void Start(AwaitTicket<ArtNetFixtureRead> ticket, ArtNetSender? sender, string? address, string? uid, int universe = 0)
    {
        if (sender == null)
        {
            ticket.Answer("failed", new ArtNetFixtureRead(string.Empty, string.Empty, string.Empty, "No Art-Net sender"));
            return;
        }
        sender.ReadFixtureAsync(address, universe, uid, ticket.Cancelled).ContinueWith(done =>
        {
            if (ticket.Cancelled.IsCancellationRequested)
            {
                ticket.Abandon();
                return;
            }
            var result = done.IsCompletedSuccessfully ? done.Result : ArtNetFixtureLabels.Failed("The request failed");
            string exit = result.Outcome switch
            {
                WebOutcome.Response => "found",
                WebOutcome.Denied => "denied",
                _ => "failed",
            };
            ticket.Answer(exit, new ArtNetFixtureRead(result.Label, result.Model, result.Manufacturer, result.Error));
        }, TaskScheduler.Default);
    }
}
