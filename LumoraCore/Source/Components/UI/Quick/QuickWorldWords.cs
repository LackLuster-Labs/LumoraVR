// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Lumora.Core.WorldBrowsing;

namespace Lumora.Core.Components.UI;

// the short words a world wears in the simple browser, the data service owns the label and device words
internal static class QuickWorldWords
{
    public static string Block(JoinBlock block) => WorldBrowsingWords.Block(block);

    public static string CreatorLine(QuickWorldEntry entry)
    {
        if (!string.IsNullOrEmpty(entry.Creator))
            return QuickWorldLocale.By(entry.Creator).Resolve();
        foreach (var session in entry.Sessions)
        {
            if (!string.IsNullOrEmpty(session.HostName))
                return QuickWorldLocale.HostedBy(session.HostName).Resolve();
        }
        return string.IsNullOrEmpty(entry.Recent?.HostName) ? string.Empty : QuickWorldLocale.HostedBy(entry.Recent!.HostName!).Resolve();
    }

    // the creator is always you in your own list, so say whether others can find it instead
    public static string MineLine(QuickWorldEntry entry)
    {
        if (entry.IsSave)
            return QuickWorldLocale.OnlySaved.Resolve();
        return entry.Record is { OwnerIsGroup: true, OwnerName: { Length: > 0 } group }
            ? QuickWorldLocale.PublishedFor(group).Resolve() : QuickWorldLocale.Published.Resolve();
    }

    public static string TemplateLine(string? template) => (template switch
    {
        "LocalHome" => QuickWorldLocale.StartHome,
        "Grid" => QuickWorldLocale.StartGrid,
        "Scratch" => QuickWorldLocale.StartScratch,
        "Shaders" => QuickWorldLocale.StartShaders,
        _ => QuickWorldLocale.Title,
    }).Resolve();

    public static string TemplateIcon(string? template) => template switch
    {
        "LocalHome" => "home",
        "Grid" => "workspace",
        "Scratch" => "wrench",
        "Shaders" => "material",
        _ => "worlds",
    };

    public static string VisitedLine(DateTime visitedAt)
    {
        var local = visitedAt.Kind == DateTimeKind.Utc ? visitedAt.ToLocalTime() : visitedAt;
        int days = (int)(DateTime.Now.Date - local.Date).TotalDays;
        return (days switch
        {
            <= 0 => QuickWorldLocale.VisitedToday,
            1 => QuickWorldLocale.VisitedYesterday,
            < 7 => QuickWorldLocale.VisitedDays(days),
            < 14 => QuickWorldLocale.VisitedLastWeek,
            < 60 => QuickWorldLocale.VisitedWeeks(days / 7),
            _ => QuickWorldLocale.VisitedMonths(days / 30),
        }).Resolve();
    }

    public static string People(int people) => (people switch
    {
        0 => QuickWorldLocale.Nobody,
        1 => QuickWorldLocale.OnePersonNow,
        _ => QuickWorldLocale.PeopleNow(people),
    }).Resolve();

    public static IEnumerable<string> Warnings(QuickWorldEntry entry)
    {
        foreach (var label in entry.Labels)
            yield return WorldBrowsingWords.Label(label);
        if (entry.Platform == WorldPlatforms.PcOnly && OperatingSystem.IsAndroid())
            yield return WorldBrowsingWords.Platform(entry.Platform);
    }

    public static string HostOf(LiveSession session)
        => !string.IsNullOrEmpty(session.HostName) ? session.HostName : session.Name;

    public static string Access(World.WorldAccessLevel level) => (level switch
    {
        World.WorldAccessLevel.Private => QuickWorldLocale.WhoInvited,
        World.WorldAccessLevel.Contacts => QuickWorldLocale.WhoFriends,
        World.WorldAccessLevel.Anyone => QuickWorldLocale.WhoAnyone,
        _ => AccessLabels.Label(level),
    }).Resolve();

    public static string AccessHint(World.WorldAccessLevel level) => (level switch
    {
        World.WorldAccessLevel.Private => QuickWorldLocale.WhoInvitedHint,
        World.WorldAccessLevel.Contacts => QuickWorldLocale.WhoFriendsHint,
        World.WorldAccessLevel.Anyone => QuickWorldLocale.WhoAnyoneHint,
        _ => AccessLabels.Hint(level, false),
    }).Resolve();
}
