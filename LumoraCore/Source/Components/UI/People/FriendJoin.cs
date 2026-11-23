// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Lumora.Core.Components.Network;
using Lumora.Nexus.Cloud.Cdn;

namespace Lumora.Core.Components.UI;

internal static class FriendJoin
{
    // missing runs on the update when the session is gone or not for this account
    public static void Go(PresenceInfo? presence, World? from, Dashboard? dash, Action missing)
    {
        string? session = presence?.SessionId;
        if (presence == null || !presence.Joinable || string.IsNullOrEmpty(session))
            return;

        var manager = Engine.Current?.WorldManager;
        if (manager != null)
        {
            foreach (var world in manager.Worlds)
            {
                if (world != null && !world.IsDestroyed && string.Equals(world.SessionID.Value, session, StringComparison.Ordinal))
                {
                    manager.FocusWorld(world);
                    return;
                }
            }
        }

        // Friends session is never on the public list, browser queries the directory by id which only returns it to
        // a friend of the host -xlinka
        var browser = manager?.UserspaceWorld?.RootSlot?.GetComponent<SessionBrowser>();
        if (browser == null)
        {
            missing();
            return;
        }
        Find(browser, session!, from, dash, missing);
    }

    private static async void Find(SessionBrowser browser, string session, World? from, Dashboard? dash, Action missing)
    {
        SessionListEntry? entry = null;
        try
        {
            entry = await browser.FindSessionAsync(session);
        }
        catch (Exception ex)
        {
            Lumora.Core.Logging.Logger.Warn($"FriendJoin: session lookup failed - {ex.Message}");
        }
        from?.RunInUpdates(0, () =>
        {
            if (entry == null || dash == null)
            {
                missing();
                return;
            }
            foreach (var screen in dash.Screens)
            {
                if (screen is WorldsScreen worlds)
                {
                    worlds.JoinListedSession(entry);
                    return;
                }
            }
        });
    }
}
