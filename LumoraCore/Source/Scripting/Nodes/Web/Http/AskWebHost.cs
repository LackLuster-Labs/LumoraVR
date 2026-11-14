// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Threading.Tasks;
using Lumora.Core.Localization;
using Lumora.Core.Networking.Web;
using Lumora.Script;

namespace Lumora.Core.Scripting;

// prompt text is the engines, never the scripts. unopenable address or text naming no host = denied, no prompt
// ignored, closed or two minutes, isnt kept
[Node("Network/Access/Request Host Access", Capability.Web, Description = "Asks the local user to allow scripts to contact a web host, reporting approval, refusal or dismissal.",
    Keywords = "permission, allow site, web permission, ask user")]
[Answers("allowed", "denied", "ignored")]
public sealed class AskWebHost : AwaitNode<HostAccessAnswer>
{
    public static void Start(ScriptContext ctx, AwaitTicket<HostAccessAnswer> ticket, string? host)
    {
        var key = ScriptWebHosts.KeyOf(host);
        var client = ScriptWebClient.Shared;
        if (key == null || client.Unreachable(key) != null)
        {
            ticket.Answer("denied", new HostAccessAnswer(key ?? string.Empty));
            return;
        }
        string reason = "WebAccess.Reason.Ahead".AsLocale("A script asks ahead to reach this host.").Resolve();
        var asking = client.Access.AskAsync(key, "a script", ctx.World.Name, reason, ticket.Cancelled);
        asking.ContinueWith(done =>
        {
            if (!done.IsCompletedSuccessfully || ticket.Cancelled.IsCancellationRequested)
            {
                ticket.Abandon();
                return;
            }
            ticket.Answer(done.Result switch
            {
                WebAccessAnswer.Allowed => "allowed",
                WebAccessAnswer.Denied => "denied",
                _ => "ignored",
            }, new HostAccessAnswer(key));
        }, TaskScheduler.Default);
    }
}
