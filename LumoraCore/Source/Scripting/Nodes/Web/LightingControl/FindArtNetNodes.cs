// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Threading.Tasks;
using Lumora.Core.Components.Network;
using Lumora.Core.Networking.ArtNet;
using Lumora.Core.Networking.Web;
using Lumora.Script;

namespace Lumora.Core.Scripting;

// goes through a sender so one user gets the prompt, not everyone, the graph runs on every machine
// results grant nothing, sending to any of them still needs its own approval
[Node("Network/Art-Net/Find Nodes", Capability.Web, Description = "Asks the local network what Art-Net devices are on it and waits 3 seconds for answers. Runs on the machine handling the sender, whose user is asked first. Fails anywhere else.",
    Keywords = "artnet, dmx, poll, discover, search, light, lighting")]
[Answers("found", "failed", "denied")]
public sealed class FindArtNetNodes : AwaitNode<ArtNetNodesFound>
{
    public static void Start(ScriptContext ctx, AwaitTicket<ArtNetNodesFound> ticket, ArtNetSender? sender)
    {
        var world = ctx.World;
        var budget = ctx.Collections;
        if (sender == null)
        {
            ticket.Answer("failed", Payload(budget, ArtNetSearchResult.Failed("No Art-Net sender")));
            return;
        }
        sender.FindNodesAsync(ticket.Cancelled).ContinueWith(done =>
        {
            if (ticket.Cancelled.IsCancellationRequested || world.IsDisposed)
            {
                ticket.Abandon();
                return;
            }
            var result = done.IsCompletedSuccessfully ? done.Result : ArtNetSearchResult.Failed("The search failed");
            // lists belong to the world thread, the budget isn't safe to count from here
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

    private static ArtNetNodesFound Payload(ScriptCollectionBudget budget, ArtNetSearchResult result)
    {
        var addresses = new ScriptList<string>(budget);
        var names = new ScriptList<string>(budget);
        var universes = new ScriptList<int>(budget);
        foreach (var node in result.Nodes)
        {
            addresses.Add(node.Address);
            names.Add(node.Name);
            universes.Add(node.Universe);
        }
        return new ArtNetNodesFound(addresses, names, universes, result.Nodes.Count, result.Error);
    }
}
