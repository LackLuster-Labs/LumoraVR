// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Lumora.Core.Localization;
using Lumora.Nexus.Cloud.Cdn;

namespace Lumora.Core.Components.UI;

internal readonly struct HostGroupOption
{
    public readonly string Id;
    public readonly string Tag;
    public readonly string Name;
    public readonly bool MembersOnly;

    public HostGroupOption(string id, string tag, string name, bool membersOnly = true)
    {
        Id = id ?? string.Empty;
        Tag = tag ?? string.Empty;
        Name = name ?? string.Empty;
        MembersOnly = membersOnly;
    }

    public bool IsEmpty => Id.Length == 0;

    // tag if set, else the name, a tagless group still has to be pickable
    public string Label => Tag.Length > 0 ? Tag : Name;
}

// display only, the worlds door reads the hosts roster not this -xlinka
internal static class HostForGroups
{
    public static readonly LocaleText Label = "Worlds.HostFor".AsLocale("Host for");
    public static readonly LocaleText Nobody = "Worlds.HostFor.Nobody".AsLocale("Nobody");

    public static LocaleText DefaultWorldName(string groupName)
        => "Worlds.HostFor.DefaultName".AsLocale("{0} world", groupName);

    // Builder and up, same rank the service requires to announce a group event
    public static bool CanHost(string? myRole)
        => string.Equals(myRole, "Owner", StringComparison.OrdinalIgnoreCase)
            || string.Equals(myRole, "Admin", StringComparison.OrdinalIgnoreCase)
            || string.Equals(myRole, "Moderator", StringComparison.OrdinalIgnoreCase)
            || string.Equals(myRole, "Builder", StringComparison.OrdinalIgnoreCase);

    // blank or unknown from an older service reads as members only, the forms starting tier
    public static World.WorldAccessLevel GroupDefault(string? level)
        => Enum.TryParse<World.WorldAccessLevel>(level, ignoreCase: true, out var parsed)
            ? SettingsCatalog.GroupJoinLevel.Clamp(parsed)
            : SettingsCatalog.GroupJoinLevel.Default;

    public static bool MembersOnlyByDefault(string? level)
        => GroupDefault(level) != World.WorldAccessLevel.GroupPublic;

    public static bool SignedIn
    {
        get
        {
            var client = Engine.Current?.CDNClient;
            return client != null && client.IsAuthenticated;
        }
    }

    public static async Task<List<HostGroupOption>> FetchAsync()
    {
        var options = new List<HostGroupOption>();
        var client = Engine.Current?.CDNClient;
        if (client == null || !client.IsAuthenticated)
            return options;

        ApiResponse<List<GroupInfo>>? mine = null;
        try
        {
            mine = await client.GetMyGroups();
        }
        catch (Exception)
        {
            return options;
        }

        if (mine is not { Success: true, Data: not null })
            return options;

        for (int i = 0; i < mine.Data.Count; i++)
        {
            var group = mine.Data[i];
            if (group == null || string.IsNullOrEmpty(group.Id) || !CanHost(group.MyRole))
                continue;
            options.Add(new HostGroupOption(group.Id, group.Tag, group.Name, MembersOnlyByDefault(group.DefaultJoinLevel)));
        }
        return options;
    }

    public static async Task<HashSet<string>> FetchMyGroupIdsAsync()
    {
        var ids = new HashSet<string>(StringComparer.Ordinal);
        var client = Engine.Current?.CDNClient;
        if (client == null || !client.IsAuthenticated)
            return ids;

        ApiResponse<List<GroupInfo>>? mine = null;
        try
        {
            mine = await client.GetMyGroups();
        }
        catch (Exception)
        {
            return ids;
        }

        if (mine is not { Success: true, Data: not null })
            return ids;

        for (int i = 0; i < mine.Data.Count; i++)
        {
            var group = mine.Data[i];
            if (group != null && !string.IsNullOrEmpty(group.Id))
                ids.Add(group.Id);
        }
        return ids;
    }
}
