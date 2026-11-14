// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Threading.Tasks;
using Lumora.Core.Networking.Web;
using Lumora.Script;

namespace Lumora.Core.Scripting;

[Node("Network/HTTP/HTTP Request", Capability.Web, Description = "Sends a web request from the machine the script runs on and carries on through next at once.",
    Keywords = "http get, http post, fetch, download, api, rest, web, url")]
[Answers("response", "failed", "denied")]
public sealed class HttpRequest : AwaitNode<HttpAnswer>
{
    public static void Start(ScriptContext ctx, AwaitTicket<HttpAnswer> ticket, string? url, WebMethod method = WebMethod.GET,
        string? headers = null, string? body = null, float timeout = 30f)
    {
        var text = url?.Trim() ?? string.Empty;
        if (!Uri.TryCreate(text, UriKind.Absolute, out var address) || (address.Scheme != Uri.UriSchemeHttp && address.Scheme != Uri.UriSchemeHttps))
        {
            ticket.Answer("failed", new HttpAnswer(0, string.Empty, string.Empty, text, "not an http or https address"));
            return;
        }

        var request = new ScriptWebRequest(address, method, headers, body, timeout);
        var sending = ScriptWebClient.Shared.SendAsync(request, ctx.WebRequester, "a script", ctx.World.Name,
            ticket.Cancelled);
        sending.ContinueWith(done => Answer(ticket, done, text), TaskScheduler.Default);
    }

    private static void Answer(AwaitTicket<HttpAnswer> ticket, Task<ScriptWebResult> done, string url)
    {
        if (done.IsCanceled || ticket.Cancelled.IsCancellationRequested)
        {
            ticket.Abandon();
            return;
        }
        if (done.IsFaulted)
        {
            ticket.Answer("failed", new HttpAnswer(0, string.Empty, string.Empty, url, "the request could not be made"));
            return;
        }
        var result = done.Result;
        var answer = new HttpAnswer(result.Status, result.Body, result.Headers, result.FinalUrl, result.Error);
        ticket.Answer(result.Outcome switch
        {
            WebOutcome.Response => "response",
            WebOutcome.Denied => "denied",
            _ => "failed",
        }, answer);
    }
}
