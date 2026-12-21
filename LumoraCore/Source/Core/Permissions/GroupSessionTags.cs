// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;

namespace Lumora.Core;

public sealed record GroupHosting(string GroupId, string GroupTag, bool MembersOnly);

// host-supplied tags may be absent, malformed or differently cased - xlinka
public static class GroupSessionTags
{
    private const string IdPrefix = "group:";
    private const string TagPrefix = "grouptag:";
    private const string AccessPrefix = "groupaccess:";

    // who a group session lets in, every group tier lists as Public so this is how the service tells them apart -
    // xlinka
    public const string AccessMembers = "groupaccess:members";
    public const string AccessPlus = "groupaccess:plus";
    public const string AccessOpen = "groupaccess:open";

    public static string? AccessTag(World.WorldAccessLevel level) => level switch
    {
        World.WorldAccessLevel.GroupMembers => AccessMembers,
        World.WorldAccessLevel.GroupPlus => AccessPlus,
        World.WorldAccessLevel.GroupPublic => AccessOpen,
        _ => null,
    };

    // the access tag follows the level, a session on no group or off the group tiers carries none - xlinka
    public static void StampAccess(List<string>? tags, string? groupId, World.WorldAccessLevel level)
    {
        if (tags == null)
            return;
        tags.RemoveAll(t => t != null && t.StartsWith(AccessPrefix, StringComparison.OrdinalIgnoreCase));
        if (string.IsNullOrWhiteSpace(groupId) || AccessTag(level) is not { } tag)
            return;
        tags.Add(tag);
    }

    // members only or members plus friends of members, anything else (open or untagged) reads as open - xlinka
    public static bool IsMembersOnly(IEnumerable<string>? tags)
    {
        if (tags == null)
            return false;
        foreach (var tag in tags)
        {
            if (string.Equals(tag, AccessMembers, StringComparison.OrdinalIgnoreCase) || string.Equals(tag, AccessPlus, StringComparison.OrdinalIgnoreCase))
                return true;
        }
        return false;
    }

    public static string IdTag(string groupId) => IdPrefix + groupId;

    public static string ShortTag(string groupTag) => TagPrefix + groupTag;

    // both tags or neither. an empty id clears the pair, so a world stops being a group world without a stale tag
    // left for the browser to filter on
    public static void Stamp(List<string>? tags, string groupId, string groupTag)
    {
        if (tags == null)
            return;

        tags.RemoveAll(t => t != null
            && (t.StartsWith(IdPrefix, StringComparison.OrdinalIgnoreCase)
                || t.StartsWith(TagPrefix, StringComparison.OrdinalIgnoreCase)
                || t.StartsWith(AccessPrefix, StringComparison.OrdinalIgnoreCase)));

        if (string.IsNullOrWhiteSpace(groupId))
            return;

        tags.Add(IdTag(groupId.Trim()));
        if (!string.IsNullOrWhiteSpace(groupTag))
            tags.Add(ShortTag(groupTag.Trim().ToUpperInvariant()));
    }

    // true only when an id came back. an id with no short tag happens when the host never read the groups tag and
    // callers cope, a short tag with no id isnt a group world
    public static bool TryRead(IEnumerable<string>? tags, out string groupId, out string groupTag)
    {
        groupId = string.Empty;
        groupTag = string.Empty;
        if (tags == null)
            return false;

        foreach (var tag in tags)
        {
            if (tag == null)
                continue;
            if (groupId.Length == 0 && tag.StartsWith(IdPrefix, StringComparison.OrdinalIgnoreCase))
                groupId = tag.Substring(IdPrefix.Length);
            else if (groupTag.Length == 0 && tag.StartsWith(TagPrefix, StringComparison.OrdinalIgnoreCase))
                groupTag = tag.Substring(TagPrefix.Length);
        }

        return groupId.Length > 0;
    }

    public static string ReadShortTag(IEnumerable<string>? tags)
    {
        TryRead(tags, out _, out var tag);
        return tag;
    }

    // session tags live only on the host. on a peer the only replicated short tag is the nametag card of a user
    // wearing that group, last resort is the id -xlinka
    public static string WorldShortTag(World? world)
    {
        if (world == null || world.IsDestroyed)
            return string.Empty;

        var settings = world.RootSlot?.GetComponent<WorldSettings>();
        string groupId = settings?.HostGroupId.Value ?? string.Empty;
        if (groupId.Length == 0)
            return string.Empty;

        var announced = ReadShortTag(world.Session?.Metadata?.Tags);
        if (announced.Length > 0)
            return announced;

        var users = world.GetAllUsers();
        for (int i = 0; i < users.Count; i++)
        {
            var user = users[i];
            if (user == null || user.IsDestroyed)
                continue;
            if (string.Equals(user.GroupId.Value, groupId, StringComparison.Ordinal)
                && user.GroupTag.Value.Length > 0)
                return user.GroupTag.Value;
        }

        return groupId;
    }
}
