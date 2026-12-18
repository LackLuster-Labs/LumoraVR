// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Lumora.Core.Math;
using Lumora.Nexus.Cloud.Cdn;

namespace Lumora.Core.Components.UI;

// words, mark and colour for a badge the service sent. our own kinds read in the players language, a staff made award
// keeps the words staff gave it -xlinka
internal static class ProfileBadgeLook
{
    public static string Icon(ProfileBadgeInfo badge)
        => badge.IsLumora ? "shield" : "star";

    public static color Tint(ProfileBadgeInfo badge) => badge.Key switch
    {
        ProfileBadgeKinds.StaffKey => DashTheme.Accent,
        ProfileBadgeKinds.ModeratorKey => DashTheme.Positive,
        _ => PeopleFormat.ParseColor(badge.Color, DashTheme.Warning),
    };

    public static string Name(ProfileBadgeInfo badge) => badge.Key switch
    {
        ProfileBadgeKinds.StaffKey => PeopleLocale.ChipStaff.Resolve(),
        ProfileBadgeKinds.ModeratorKey => PeopleLocale.ChipModerator.Resolve(),
        _ => badge.Name,
    };

    // own = the editor, which says why it can't be switched off. anyone else's profile just says where it came from
    public static string Line(ProfileBadgeInfo badge, bool own = false)
    {
        if (badge.IsLumora)
            return (own ? ProfileLocale.BadgesLumoraLine : ProfileLocale.BadgesLumora).Resolve();
        if (badge.Key.StartsWith(ProfileBadgeKinds.TierPrefix, StringComparison.Ordinal))
            return badge.Since is DateTime since && since > DateTime.MinValue.AddDays(1)
                ? ProfileLocale.BadgeSince(PeopleFormat.MonthYear(since)).Resolve()
                : ProfileLocale.BadgeSupporter.Resolve();
        return badge.Description;
    }
}
