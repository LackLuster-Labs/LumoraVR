// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Localization;
using Lumora.Nexus.Cloud.Cdn;

namespace Lumora.Core.Components.UI;

internal static class FriendJoinAccess
{
    public static bool HasLocation(PresenceInfo? presence)
        => presence is { IsOnline: true, IsPrivate: false } && !string.IsNullOrEmpty(presence.SessionId);

    public static bool CanJoin(PresenceInfo? presence)
        => HasLocation(presence) && presence!.Joinable && presence.JoinStatus is null or "allowed";

    public static LocaleText Reason(PresenceInfo? presence)
        => presence?.JoinStatus switch
        {
            "restricted" => PeopleLocale.JoinRestricted,
            "ended" => PeopleLocale.JoinEnded,
            "full" => PeopleLocale.JoinFull,
            _ => PeopleLocale.JoinMissing,
        };
}
