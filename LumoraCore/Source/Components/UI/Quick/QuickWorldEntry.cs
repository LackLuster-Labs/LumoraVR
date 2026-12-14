// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Lumora.Core.WorldBrowsing;
using Lumora.Nexus.Cloud.Cdn;

namespace Lumora.Core.Components.UI;

// one world as the simple browser shows it, a published record, its live sessions, or both
internal sealed class QuickWorldEntry
{
    // the world id when there is one, else the session or visit it came from
    public string Key = string.Empty;
    public string? WorldId;
    public string Name = string.Empty;
    public string Creator = string.Empty;
    public string Description = string.Empty;
    public string? PictureHash;
    public string? PictureUrl;
    public bool Mature;
    // "" = not known, a badge only, never used to hide anything
    public string Platform = string.Empty;
    public readonly List<string> Labels = new();
    public readonly List<LiveSession> Sessions = new();
    public long Visits;
    public PublishedWorldInfo? Record;
    public RecentVisit? Recent;

    public bool Published => WorldId != null && WorldId.StartsWith("W-", StringComparison.Ordinal);

    public int People
    {
        get
        {
            int count = 0;
            foreach (var session in Sessions)
                count += session.People;
            return count;
        }
    }

    public int Capacity
    {
        get
        {
            int count = 0;
            foreach (var session in Sessions)
                count += session.Capacity;
            return count;
        }
    }

    public int FriendCount
    {
        get
        {
            int count = 0;
            foreach (var session in Sessions)
                count += session.Friends.Count;
            return count;
        }
    }

    public IEnumerable<FriendInfo> Friends
    {
        get
        {
            foreach (var session in Sessions)
            {
                foreach (var friend in session.Friends)
                    yield return friend;
            }
        }
    }

    // the session a friend is in, one you can get into first
    public (LiveSession Session, FriendInfo Friend)? FriendPick(string? friendId = null)
    {
        (LiveSession, FriendInfo)? blocked = null;
        foreach (var session in Sessions)
        {
            foreach (var friend in session.Friends)
            {
                if (friendId != null && !string.Equals(friend.UserId, friendId, StringComparison.Ordinal))
                    continue;
                if (WorldDirectory.CanJoin(session) == JoinBlock.None)
                    return (session, friend);
                blocked ??= (session, friend);
            }
        }
        return blocked;
    }

    // the busiest one that still has room, the open session the middle button takes you to
    public LiveSession? Busiest
    {
        get
        {
            LiveSession? best = null;
            foreach (var session in Sessions)
            {
                if (WorldDirectory.CanJoin(session) != JoinBlock.None)
                    continue;
                if (best == null || session.People > best.People)
                    best = session;
            }
            return best;
        }
    }

    public void Attach(IEnumerable<LiveSession> sessions)
    {
        foreach (var session in sessions)
        {
            bool known = false;
            foreach (var held in Sessions)
            {
                if (string.Equals(held.SessionId, session.SessionId, StringComparison.Ordinal))
                {
                    known = true;
                    break;
                }
            }
            if (!known)
                Sessions.Add(session);
        }
    }

    public static string KeyOf(LiveSession session)
        => !string.IsNullOrEmpty(session.ListedWorldId) ? session.ListedWorldId!
            : !string.IsNullOrEmpty(session.WorldId) ? session.WorldId : "s:" + session.SessionId;

    public static QuickWorldEntry FromWorld(PublishedWorldInfo world)
    {
        var entry = new QuickWorldEntry { Key = world.Id, WorldId = world.Id };
        entry.Fill(world);
        return entry;
    }

    public static QuickWorldEntry FromSession(LiveSession session)
    {
        string key = KeyOf(session);
        var entry = new QuickWorldEntry
        {
            Key = key,
            WorldId = key.StartsWith("s:", StringComparison.Ordinal) ? null : key,
            Name = session.Name,
            Description = session.Description,
            PictureUrl = string.IsNullOrEmpty(session.ThumbnailUrl) ? null : session.ThumbnailUrl,
            Mature = session.Mature,
        };
        entry.Sessions.Add(session);
        if (entry.Published && WorldDirectory.Cached(key) is { } record)
            entry.Fill(record);
        return entry;
    }

    public static QuickWorldEntry FromRecent(RecentVisit visit)
    {
        var record = visit.World;
        var entry = record != null ? FromWorld(record) : new QuickWorldEntry
        {
            Key = visit.WorldId ?? "r:" + visit.Key,
            WorldId = visit.WorldId,
            Name = visit.Name,
            PictureHash = visit.ThumbnailHash,
        };
        entry.Recent = visit;
        return entry;
    }

    public void Fill(PublishedWorldInfo world)
    {
        Record = world;
        if (!string.IsNullOrEmpty(world.Name))
            Name = world.Name;
        Creator = world.OwnerName ?? string.Empty;
        if (!string.IsNullOrEmpty(world.Description))
            Description = world.Description;
        if (!string.IsNullOrEmpty(world.ThumbnailHash))
            PictureHash = world.ThumbnailHash;
        Mature |= world.Mature;
        Platform = world.Platform ?? string.Empty;
        Labels.Clear();
        if (world.Labels != null)
            Labels.AddRange(world.Labels);
        Visits = world.Visits;
    }
}
