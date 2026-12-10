// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Lumora.Core.Math;
using Lumora.Core.WorldBrowsing;

namespace Lumora.Core.Components.UI;

// the short words a world wears in the simple browser, the data service owns the label and device words
internal static class QuickWorldWords
{
    // 18+ first, then the device badge, then the creator's content labels
    public static IEnumerable<(string Word, color Tone)> Chips(QuickWorldEntry entry)
    {
        if (entry.Mature)
            yield return (QuickWorldLocale.Mature.Resolve(), DashTheme.Negative);
        if (!string.IsNullOrEmpty(entry.Platform))
            yield return (WorldBrowsingWords.Platform(entry.Platform), DashTheme.Text);
        foreach (var label in entry.Labels)
            yield return (WorldBrowsingWords.Label(label), DashTheme.Warning);
    }

    public static string Block(JoinBlock block) => WorldBrowsingWords.Block(block);

    public static string FriendsLine(QuickWorldEntry entry)
    {
        string? first = null;
        string? second = null;
        int count = 0;
        foreach (var friend in entry.Friends)
        {
            count++;
            if (first == null)
                first = friend.Username;
            else if (second == null)
                second = friend.Username;
        }
        if (first == null)
            return string.Empty;
        if (count == 1)
            return QuickWorldLocale.FriendHere(first).Resolve();
        if (count == 2)
            return QuickWorldLocale.TwoFriendsHere(first, second!).Resolve();
        return QuickWorldLocale.FriendsHere(first, count - 1).Resolve();
    }

    public static string CreatorLine(QuickWorldEntry entry)
    {
        if (!string.IsNullOrEmpty(entry.Creator))
            return QuickWorldLocale.By(entry.Creator).Resolve();
        foreach (var session in entry.Sessions)
        {
            if (!string.IsNullOrEmpty(session.HostName))
                return QuickWorldLocale.HostedBy(session.HostName).Resolve();
        }
        return string.Empty;
    }

    public static string VisitedLine(DateTime visitedAt)
    {
        var local = visitedAt.Kind == DateTimeKind.Utc ? visitedAt.ToLocalTime() : visitedAt;
        int days = (int)(DateTime.Now.Date - local.Date).TotalDays;
        if (days <= 0)
            return QuickWorldLocale.VisitedToday.Resolve();
        if (days == 1)
            return QuickWorldLocale.VisitedYesterday.Resolve();
        return QuickWorldLocale.VisitedDays(days).Resolve();
    }

    public static string HostOf(LiveSession session)
        => !string.IsNullOrEmpty(session.HostName) ? session.HostName : session.Name;
}
