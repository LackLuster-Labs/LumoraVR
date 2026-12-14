// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Threading.Tasks;
using Lumora.Core.Components.Network;
using Lumora.Core.Networking.ArtNet;
using Lumora.Core.Networking.Web;
using Lumora.Script;

namespace Lumora.Core.Scripting;

// reads the table the device already keeps, never starts discovery cos that disturbs the line
// needs its own approval for this one device
[Node("Network/Art-Net/List Fixtures", Capability.Web, Description = "Asks a device which RDM fixtures hang off its port on a universe, waiting 3 seconds, and answers with their ids. Read only. Blank address means the sender's device. Its own yes.",
    Keywords = "artnet, dmx, light, lighting, rdm, tod, table of devices, uid, discover")]
[Answers("found", "failed", "denied")]
public sealed class ListArtNetFixtures : AwaitNode<ArtNetFixturesFound>
{
    public static void Start(ScriptContext ctx, AwaitTicket<ArtNetFixturesFound> ticket, ArtNetSender? sender, string? address, int universe = 0)
    {
        var world = ctx.World;
        var budget = ctx.Collections;
        if (sender == null)
        {
            ticket.Answer("failed", Payload(budget, ArtNetFixtureList.Failed("No Art-Net sender")));
            return;
        }
        sender.ListFixturesAsync(address, universe, ticket.Cancelled).ContinueWith(done =>
        {
            if (ticket.Cancelled.IsCancellationRequested || world.IsDisposed)
            {
                ticket.Abandon();
                return;
            }
            var result = done.IsCompletedSuccessfully ? done.Result : ArtNetFixtureList.Failed("The request failed");
            // lists are world thread only, the budget isn't safe to count from here
            world.RunSynchronously(() =>
            {
                string exit = result.Outcome switch
                {
                    WebOutcome.Response => "found",
                    WebOutcome.Denied => "denied",
                    _ => "failed",
                };
                ticket.Answer(exit, Payload(budget, result));
            });
        }, TaskScheduler.Default);
    }

    private static ArtNetFixturesFound Payload(ScriptCollectionBudget budget, ArtNetFixtureList result)
    {
        var uids = new ScriptList<string>(budget);
        foreach (string uid in result.Uids)
            uids.Add(uid);
        return new ArtNetFixturesFound(uids, result.Uids.Count, result.Total, result.Error);
    }
}
