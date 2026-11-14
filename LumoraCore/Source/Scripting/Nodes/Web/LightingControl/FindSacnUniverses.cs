// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Threading.Tasks;
using Lumora.Core.Components.Network;
using Lumora.Core.Networking.Sacn;
using Lumora.Core.Networking.Web;
using Lumora.Script;

namespace Lumora.Core.Scripting;

// listen only, a group join is all that leaves this machine
// goes through a receiver so one user gets the prompt, not everyone, the graph runs on every machine
[Node("Network/sACN/Find Universes", Capability.Web, Description = "Listens 11 seconds for what sources on the network say they carry, and answers with lists side by side. On the yes to receive. Runs on the machine handling the receiver, and fails anywhere else.",
    Keywords = "sacn, e1.31, dmx, light, lighting, discovery, universe discovery, search, list")]
[Answers("found", "failed", "denied")]
public sealed class FindSacnUniverses : AwaitNode<SacnUniversesFound>
{
    public static void Start(ScriptContext ctx, AwaitTicket<SacnUniversesFound> ticket, SacnReceiver? receiver)
    {
        var world = ctx.World;
        var budget = ctx.Collections;
        if (receiver == null)
        {
            ticket.Answer("failed", SacnUniverseLists.Found(budget, SacnUniverseSearchResult.Failed("No sACN receiver")));
            return;
        }
        receiver.FindUniversesAsync(ticket.Cancelled).ContinueWith(done =>
        {
            if (ticket.Cancelled.IsCancellationRequested || world.IsDisposed)
            {
                ticket.Abandon();
                return;
            }
            var result = done.IsCompletedSuccessfully ? done.Result : SacnUniverseSearchResult.Failed("The search failed");
            // lists belong to the world thread, the budget isn't safe to count from here
            world.RunSynchronously(() =>
            {
                string exit = result.Outcome switch
                {
                    WebOutcome.Response => "found",
                    WebOutcome.Denied => "denied",
                    _ => "failed",
                };
                ticket.Answer(exit, SacnUniverseLists.Found(budget, result));
            });
        }, TaskScheduler.Default);
    }
}
