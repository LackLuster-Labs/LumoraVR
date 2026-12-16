// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Lumora.Core.Localization;
using Lumora.Nexus.Cloud.Cdn;

namespace Lumora.Core.Components.UI;

// the service's per-group permissions, each the lowest role allowed. a group page from an older service carries none,
// which reads as the defaults that service enforced anyway. the service decides, this only shapes the page -xlinka
internal static class GroupPermits
{
    public const string OpenWorlds = "OpenWorlds";
    public const string OpenUnpublishedWorlds = "OpenUnpublishedWorlds";
    public const string SpawnItems = "SpawnItems";
    public const string SaveItems = "SaveItems";
    public const string DeleteItems = "DeleteItems";
    public const string ShareItems = "ShareItems";
    public const string PostNews = "PostNews";
    public const string ManageRequests = "ManageRequests";
    public const string KickMembers = "KickMembers";
    public const string BanMembers = "BanMembers";
    public const string SetStorage = "SetStorage";

    // highest first, the same ladder the service ranks by
    public static readonly string[] Roles = { "Owner", "Admin", "Moderator", "Builder", "Member" };

    internal readonly struct Entry
    {
        public readonly string Key;
        public readonly string Default;
        public readonly LocaleText Label;

        public Entry(string key, string fallback, LocaleText label)
        {
            Key = key;
            Default = fallback;
            Label = label;
        }
    }

    // the order the admin page and the about tab list them in
    public static readonly Entry[] All =
    {
        new(OpenWorlds, "Member", GroupsLocale.PermitOpenWorlds),
        new(OpenUnpublishedWorlds, "Member", GroupsLocale.PermitOpenUnpublished),
        new(SpawnItems, "Member", GroupsLocale.PermitSpawnItems),
        new(SaveItems, "Builder", GroupsLocale.PermitSaveItems),
        new(DeleteItems, "Moderator", GroupsLocale.PermitDeleteItems),
        new(ShareItems, "Admin", GroupsLocale.PermitShareItems),
        new(PostNews, "Builder", GroupsLocale.PermitPostNews),
        new(ManageRequests, "Moderator", GroupsLocale.PermitManageRequests),
        new(KickMembers, "Moderator", GroupsLocale.PermitKickMembers),
        new(BanMembers, "Admin", GroupsLocale.PermitBanMembers),
        new(SetStorage, "Admin", GroupsLocale.PermitSetStorage),
    };

    public static int Rank(string? role)
    {
        if (string.IsNullOrEmpty(role))
            return int.MaxValue;
        for (int i = 0; i < Roles.Length; i++)
        {
            if (string.Equals(Roles[i], role, StringComparison.Ordinal))
                return i;
        }
        return int.MaxValue;
    }

    public static string DefaultOf(string key)
    {
        foreach (var entry in All)
        {
            if (entry.Key == key)
                return entry.Default;
        }
        return "Admin";
    }

    // a role nobody knows reads as the default, as the service reads it
    public static string RoleFor(GroupInfo? group, string key)
    {
        if (group?.Permissions != null && group.Permissions.TryGetValue(key, out var role) && Rank(role) != int.MaxValue)
            return role;
        return DefaultOf(key);
    }

    public static bool Allows(GroupInfo? group, string key)
        => group != null && !string.IsNullOrEmpty(group.MyRole) && Rank(group.MyRole) <= Rank(RoleFor(group, key));

    // the role and up, or owner only when it is the top one
    public static string Reach(string role)
        => Rank(role) == 0 ? GroupsLocale.PermitOwnerOnly.Resolve() : GroupsLocale.PermitAndUp(GroupsLocale.Role(role)).Resolve();
}
