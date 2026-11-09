// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Core.Networking.Web;

// Status is HTTP status for a response, otherwise 0; Headers includes content headers as one Name: value per line
// FinalUrl is the last requested URL; Error is empty for responses and a short failure reason otherwise - xlinka
public sealed record ScriptWebResult(WebOutcome Outcome, int Status, string Body, string Headers, string FinalUrl, string Error)
{
    internal static ScriptWebResult Failed(string url, string error)
        => new(WebOutcome.Failed, 0, string.Empty, string.Empty, url, error);

    internal static ScriptWebResult Denied(string url, string error)
        => new(WebOutcome.Denied, 0, string.Empty, string.Empty, url, error);
}
