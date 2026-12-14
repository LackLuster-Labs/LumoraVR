// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Core.Networking.Web;

public sealed record ScriptWebSocketResult(WebOutcome Outcome, ScriptWebSocket? Socket, string Url, string Error)
{
    internal static ScriptWebSocketResult Opened(string url, ScriptWebSocket socket)
        => new(WebOutcome.Response, socket, url, string.Empty);

    internal static ScriptWebSocketResult Failed(string url, string error)
        => new(WebOutcome.Failed, null, url, error);

    internal static ScriptWebSocketResult Denied(string url, string error)
        => new(WebOutcome.Denied, null, url, error);
}
