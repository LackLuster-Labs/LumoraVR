// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Godot;

namespace Lumora.Source.UI;

internal static class WindowVSync
{
    public static DisplayServer.VSyncMode Resolve(string? choice, bool headsetOwnsTiming, bool linux, bool background)
    {
        if (headsetOwnsTiming || (linux && background))
            return DisplayServer.VSyncMode.Disabled;

        return (choice ?? "fifo").Trim().ToLowerInvariant() switch
        {
            "off" or "disabled" or "0" or "false" => DisplayServer.VSyncMode.Disabled,
            "mailbox" => DisplayServer.VSyncMode.Mailbox,
            "adaptive" => DisplayServer.VSyncMode.Adaptive,
            _ => DisplayServer.VSyncMode.Enabled,
        };
    }
}
