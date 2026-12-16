// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Lumora.Core.Localization;
using Lumora.Core.Social;
using Lumora.Nexus.Cloud.Cdn;

namespace Lumora.Core.Components.UI;

internal static class FriendJoinAccess
{
    public static bool HasLocation(PresenceInfo? presence)
        => presence is { IsOnline: true, IsPrivate: false } && !string.IsNullOrEmpty(presence.SessionId);

    public static bool CanJoin(PresenceInfo? presence)
        => HasLocation(presence) && (presence!.Joinable && presence.JoinStatus is null or "allowed" || OpenHere(presence.SessionId) != null);

    // Ask only when the service says that client takes asks, an older one never does and gets a greyed Join - xlinka
    public static FriendDoor DoorOf(string friendId, PresenceInfo? presence)
    {
        if (!HasLocation(presence))
            return FriendDoor.None;
        if (CanJoin(presence))
            return FriendDoor.Join;
        if (presence!.JoinStatus != "restricted")
            return FriendDoor.Shut;
        return (Engine.Current?.Social?.JoinAskOf(friendId, presence.SessionId) ?? JoinAskPhase.None) switch
        {
            JoinAskPhase.Asked => FriendDoor.Asked,
            JoinAskPhase.Waiting => FriendDoor.Waiting,
            JoinAskPhase.Failed => FriendDoor.Failed,
            JoinAskPhase.Invited => FriendDoor.Invited,
            _ => presence.TakesAsks ? FriendDoor.Ask : FriendDoor.Shut,
        };
    }

    public static bool IsLive(FriendDoor door) => door is FriendDoor.Join or FriendDoor.Ask or FriendDoor.Invited;

    public static LocaleText Label(FriendDoor door) => door switch
    {
        FriendDoor.Ask or FriendDoor.Failed => JoinAskLocale.AskShort,
        FriendDoor.Asked or FriendDoor.Waiting => JoinAskLocale.Asked,
        _ => PeopleLocale.Join,
    };

    public static string Tip(FriendDoor door, string name, PresenceInfo? presence) => door switch
    {
        FriendDoor.Ask => JoinAskLocale.AskTip(name).Resolve(),
        FriendDoor.Failed => JoinAskLocale.FailedTip.Resolve(),
        FriendDoor.Shut => Reason(presence).Resolve(),
        _ => string.Empty,
    };

    // shown instead of the location, null = keep showing the location
    public static string? LineOf(FriendDoor door) => door switch
    {
        FriendDoor.Waiting => JoinAskLocale.Waiting.Resolve(),
        FriendDoor.Failed => JoinAskLocale.Failed.Resolve(),
        FriendDoor.Invited => JoinAskLocale.Invited.Resolve(),
        _ => null,
    };

    public static World? OpenHere(string? sessionId)
    {
        var manager = Engine.Current?.WorldManager;
        if (manager == null || string.IsNullOrEmpty(sessionId))
            return null;
        foreach (var world in manager.Worlds)
        {
            if (world != null && !world.IsDestroyed && string.Equals(world.SessionID.Value, sessionId, StringComparison.Ordinal))
                return world;
        }
        return null;
    }

    public static LocaleText Reason(PresenceInfo? presence)
        => presence?.JoinStatus switch
        {
            "restricted" => PeopleLocale.JoinRestricted,
            "ended" => PeopleLocale.JoinEnded,
            "full" => PeopleLocale.JoinFull,
            _ => PeopleLocale.JoinMissing,
        };
}
