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
    // base64, a session on the local network sends its picture along
    public string? PictureInline;
    public bool Mature;
    // "" = not known, a badge only, never used to hide anything
    public string Platform = string.Empty;
    public readonly List<string> Labels = new();
    public readonly List<LiveSession> Sessions = new();
    public long Visits;
    public PublishedWorldInfo? Record;
    public RecentVisit? Recent;
    // set for a save in the accounts own inventory
    public string? ItemId;
    public string? ItemFolder;
    // set for a world that ships with the game
    public string? Template;
    public World? Open;
    public string Icon = "worlds";

    public bool IsSave => ItemId != null;

    public bool Published => WorldId != null && WorldId.StartsWith("W-", StringComparison.Ordinal);

    public int People
    {
        get
        {
            if (Open != null)
                return Open.IsDestroyed ? 0 : QuickMenu.PeopleIn(Open);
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
            int room = 0;
            foreach (var session in Sessions)
                room += session.Capacity;
            return room;
        }
    }

    public WorldMode? Mode
        => Open is { IsDestroyed: false } ? Open.Mode
            : Enum.TryParse<WorldMode>(Record?.ModeLock ?? Record?.Version?.Mode ?? (Sessions.Count > 0 ? Sessions[0].Mode : null), ignoreCase: true, out var mode) ? mode : null;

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

    // busiest full session, to wait for when nothing else can be joined
    public LiveSession? FullOne
    {
        get
        {
            LiveSession? best = null;
            foreach (var session in Sessions)
            {
                if (WorldDirectory.CanJoin(session) == JoinBlock.Full && (best == null || session.People > best.People))
                    best = session;
            }
            return best;
        }
    }

    public LiveSession? Here
    {
        get
        {
            foreach (var session in Sessions)
            {
                if (session.IsOpenHere)
                    return session;
            }
            return null;
        }
    }

    public const string SaveKey = "save:";

    public static string KeyOfSave(string itemId) => SaveKey + itemId;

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
            PictureInline = string.IsNullOrEmpty(session.ThumbnailBase64) ? null : session.ThumbnailBase64,
            Mature = session.Mature,
        };
        entry.Sessions.Add(session);
        if (entry.Published && WorldDirectory.Peek(key) is { } record)
            entry.Fill(record);
        return entry;
    }

    public static QuickWorldEntry FromSave(in InventoryEntry save) => new()
    {
        Key = KeyOfSave(save.Id),
        ItemId = save.Id,
        ItemFolder = save.FolderId,
        Name = save.Name,
        PictureHash = save.ThumbnailHash,
    };

    public static QuickWorldEntry FromTemplate(string template, string name, string icon) => new()
    {
        Key = "template:" + template,
        Template = template,
        Name = name,
        Icon = icon,
    };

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
