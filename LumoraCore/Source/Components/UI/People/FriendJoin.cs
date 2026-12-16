// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Lumora.Core.Components.Network;
using Lumora.Nexus.Cloud.Cdn;

namespace Lumora.Core.Components.UI;

internal static class FriendJoin
{
    // missing gets the text to show when the press led nowhere
    public static void Press(string friendId, PresenceInfo? presence, World? from, Dashboard? dash, Action<string> missing)
    {
        switch (FriendJoinAccess.DoorOf(friendId, presence))
        {
            case FriendDoor.Ask:
                Ask(friendId, presence!.SessionId!, from, missing);
                break;
            case FriendDoor.Invited:
                if (Engine.Current?.Social?.JoinInviteFrom(friendId, presence!.SessionId) is { } invite)
                    NoticeTargets.Join(invite, JoinAskLocale.Invited.Resolve())();
                break;
            case FriendDoor.Asked:
            case FriendDoor.Waiting:
            case FriendDoor.Failed:
                break;
            default:
                Go(presence, from, dash, missing);
                break;
        }
    }

    private static async void Ask(string friendId, string session, World? from, Action<string> missing)
    {
        var social = Engine.Current?.Social;
        if (social == null)
            return;
        bool went = false;
        try
        {
            went = (await social.AskToJoinAsync(friendId, session)).Success;
        }
        catch (Exception ex)
        {
            Lumora.Core.Logging.Logger.Warn($"FriendJoin: asking to join failed - {ex.Message}");
        }
        if (went || from == null || from.IsDestroyed)
            return;
        from.RunInUpdates(0, () =>
        {
            if (!from.IsDestroyed)
                missing(PeopleLocale.JoinMissing.Resolve());
        });
    }

    public static void Go(PresenceInfo? presence, World? from, Dashboard? dash, Action<string> missing)
    {
        string? session = presence?.SessionId;
        if (!FriendJoinAccess.CanJoin(presence))
        {
            missing(FriendJoinAccess.Reason(presence).Resolve());
            return;
        }

        var manager = Engine.Current?.WorldManager;
        if (FriendJoinAccess.OpenHere(session) is { } open)
        {
            manager!.FocusWorld(open);
            return;
        }

        // Friends session is never on the public list, browser queries the directory by id which only returns it to
        // a friend of the host -xlinka
        var browser = manager?.UserspaceWorld?.RootSlot?.GetComponent<SessionBrowser>();
        if (browser == null)
        {
            missing(PeopleLocale.JoinMissing.Resolve());
            return;
        }
        Find(browser, session!, from, dash, missing);
    }

    private static async void Find(SessionBrowser browser, string session, World? from, Dashboard? dash, Action<string> missing)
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
        if (from == null || from.IsDestroyed)
            return;
        from.RunInUpdates(0, () =>
        {
            if (from.IsDestroyed)
                return;
            if (entry == null || dash == null || dash.IsDestroyed)
            {
                missing(PeopleLocale.JoinMissing.Resolve());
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
            missing(PeopleLocale.JoinMissing.Resolve());
        });
    }
}
