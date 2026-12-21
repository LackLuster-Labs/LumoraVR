// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;

namespace Lumora.Server.Terminal;

public static class ConsoleKinds
{
    // auto picks prompt only on a real terminal, never under a service manager or with anything redirected - xlinka
    public static ConsoleKind Pick(string mode, bool inputRedirected, bool outputRedirected, string? term, bool underService)
    {
        bool terminal = !inputRedirected && !outputRedirected && !string.Equals(term, "dumb", StringComparison.Ordinal) && !underService;
        return mode switch
        {
            "plain" => ConsoleKind.Plain,
            "prompt" => terminal ? ConsoleKind.Prompt : ConsoleKind.Plain,
            _ => terminal ? ConsoleKind.Prompt : ConsoleKind.Plain,
        };
    }

    public static bool UnderService()
        => !string.IsNullOrEmpty(Environment.GetEnvironmentVariable("NOTIFY_SOCKET"))
           || !string.IsNullOrEmpty(Environment.GetEnvironmentVariable("INVOCATION_ID"));
}
