// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Lumora.Core.Components.Network;
using Lumora.Nexus.Cloud;
using Lumora.Nexus.Cloud.Cdn;

namespace Lumora.Core.WorldBrowsing;

// one joinable session as the browsers show it, read once from the session list. Entry goes to the existing join
// paths unchanged -xlinka
public sealed class LiveSession
{
    public SessionListEntry Entry { get; }

    public string SessionId => Entry.SessionId;

    // a published world's W- id, a host's saved world's L- id, empty when the host named none
    public string WorldId => Entry.WorldId ?? string.Empty;

    // the id only when the directory vouched for it
    public string? ListedWorldId => Entry.ListedWorldId;

    public bool Published => WorldId.StartsWith("W-", StringComparison.Ordinal);

    public string Name => Entry.Name ?? string.Empty;
    public string Description => Entry.Description ?? string.Empty;
    public string HostName => Entry.HostUsername ?? string.Empty;
    public string HostUserId => Entry.HostUserId ?? string.Empty;
    public int People => Entry.ActiveUsers;
    public int Capacity => Entry.MaxUsers;
    public bool HasSpace => Entry.HasSpace;
    public bool Mature => Entry.Mature;
    public SessionVisibility Access => Entry.Visibility;
    public SessionSource Source => Entry.Source;
    public DateTime? StartedUtc => Entry.StartedUtc;
    public string ThumbnailUrl => Entry.ThumbnailUrl ?? string.Empty;
    public string? ThumbnailBase64 => Entry.ThumbnailBase64;
    public string Region => Entry.Region ?? string.Empty;

    // the mode the host announced, Builder, Social or Event, empty when none
    public string Mode { get; }
    public string GroupId { get; }
    public string GroupTag { get; }
    // a group session only members (or friends of members) may join, see GroupSessionTags.IsMembersOnly - xlinka
    public bool MembersOnly { get; }
    public string Language { get; }
    public string Category { get; }
    public IReadOnlyList<string> Moods { get; }
    public IReadOnlyList<string> Tags { get; }

    // friends inside by their presence, for faces
    public IReadOnlyList<FriendInfo> Friends { get; }

    public int? PingMs { get; }

    // this machine hosts it
    public bool IsMine { get; }

    // this machine is in it already
    public bool IsOpenHere { get; }

    internal LiveSession(SessionListEntry entry, IReadOnlyList<FriendInfo> friends, int? pingMs, bool mine, bool openHere)
    {
        Entry = entry;
        Friends = friends;
        PingMs = pingMs;
        IsMine = mine;
        IsOpenHere = openHere || mine;
        Mode = ReadMode(entry.Tags);
        GroupSessionTags.TryRead(entry.Tags, out var groupId, out var groupTag);
        GroupId = groupId;
        GroupTag = groupTag;
        MembersOnly = GroupSessionTags.IsMembersOnly(entry.Tags);
        SessionListingTags.Read(entry.Tags, out var language, out var category, out var moods);
        Language = language;
        Category = category;
        Moods = moods;
        Tags = WorldTags.Clean(entry.Tags);
    }

    private static string ReadMode(IEnumerable<string>? tags)
    {
        if (tags == null)
            return string.Empty;
        foreach (var tag in tags)
        {
            if (tag == null || !tag.StartsWith("mode:", StringComparison.OrdinalIgnoreCase))
                continue;
            if (Enum.TryParse(tag[5..], ignoreCase: true, out WorldMode mode))
                return mode.ToString();
        }
        return string.Empty;
    }

    public override string ToString() => $"{Name} ({People}/{Capacity}) {HostName}";
}
