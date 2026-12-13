// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Lumora.Core.Components.Network;
using Lumora.Core.Security.Integrity;
using Lumora.Core.Social;
using Lumora.Nexus.Cloud.Cdn;

namespace Lumora.Core.WorldBrowsing;

// live sessions come from the userspace session list, plus friends' sessions found by id when the open list
// doesn't carry them. one snapshot serves every shelf for a moment -xlinka
public static partial class WorldDirectory
{
    private const long SnapshotMs = 400;
    private static readonly TimeSpan FriendLookupEvery = TimeSpan.FromSeconds(20);
    private static readonly IReadOnlyList<FriendInfo> NoFriends = Array.Empty<FriendInfo>();
    private static readonly object SnapshotGate = new();
    private static List<LiveSession> _snapshot = new();
    private static long _snapshotAt = -100_000;

    private sealed class FriendLookup
    {
        public volatile SessionListEntry? Entry;
        public volatile bool Asking;
        public DateTime AskedAt = DateTime.MinValue;
    }

    private static readonly ConcurrentDictionary<string, FriendLookup> FriendLookups = new(StringComparer.OrdinalIgnoreCase);

    public static IReadOnlyList<LiveSession> Sessions(SessionFilter? filter = null)
    {
        filter ??= new SessionFilter();
        var text = filter.Text?.Trim();
        var found = new List<LiveSession>();
        foreach (var session in Snapshot())
        {
            if (!filter.IncludeOpenHere && session.IsOpenHere)
                continue;
            if (filter.HasSpace && !session.HasSpace)
                continue;
            if (filter.WithFriends && session.Friends.Count == 0)
                continue;
            if (!string.IsNullOrEmpty(filter.Category) && !string.Equals(session.Category, filter.Category, StringComparison.OrdinalIgnoreCase))
                continue;
            if (!string.IsNullOrEmpty(filter.Language) && !string.Equals(session.Language, filter.Language, StringComparison.OrdinalIgnoreCase))
                continue;
            if (!string.IsNullOrEmpty(filter.Mood) && !session.Moods.Contains(filter.Mood.Trim().ToLowerInvariant()))
                continue;
            if (!string.IsNullOrEmpty(filter.Region) && !string.Equals(session.Region, filter.Region, StringComparison.OrdinalIgnoreCase))
                continue;
            if (!string.IsNullOrEmpty(filter.WorldId) && !string.Equals(session.WorldId, filter.WorldId, StringComparison.Ordinal))
                continue;
            if (!string.IsNullOrEmpty(text) && !Mentions(session, text))
                continue;
            found.Add(session);
        }
        Sort(found, filter.Sort);
        return found;
    }

    public static IReadOnlyList<LiveSession> FriendSessions() => Sessions(new SessionFilter { WithFriends = true, Sort = SessionSort.Friends });

    // online friends whose place has no joinable listing here, private, unlisted or on another build
    public static IReadOnlyList<FriendInfo> FriendsElsewhere()
    {
        var social = Engine.Current?.Social;
        if (social == null)
            return NoFriends;
        var listed = new HashSet<string>(Snapshot().Select(s => s.SessionId), StringComparer.OrdinalIgnoreCase);
        var away = new List<FriendInfo>();
        foreach (var friend in social.Friends)
        {
            var presence = friend.Presence;
            if (presence == null || !presence.IsOnline)
                continue;
            if (!string.IsNullOrEmpty(presence.SessionId) ? !listed.Contains(presence.SessionId!) : presence.IsPrivate || !string.IsNullOrEmpty(presence.WorldName))
                away.Add(friend);
        }
        away.Sort(static (a, b) => string.Compare(a.Username, b.Username, StringComparison.OrdinalIgnoreCase));
        return away;
    }

    // categories with the most people first, sessions busiest first inside each
    public static IReadOnlyList<SessionShelf> HappeningNow(int perShelf = 12)
    {
        var shelves = new List<SessionShelf>();
        foreach (var group in Sessions().GroupBy(s => s.Category, StringComparer.OrdinalIgnoreCase))
        {
            var sessions = group.ToList();
            shelves.Add(new SessionShelf(group.Key, sessions.Sum(s => s.People), sessions.Take(System.Math.Max(1, perShelf)).ToList()));
        }
        shelves.Sort(static (a, b) => b.People != a.People ? b.People.CompareTo(a.People) : string.CompareOrdinal(a.Category, b.Category));
        return shelves;
    }

    public static LiveWorld LiveOf(string worldId)
    {
        if (string.IsNullOrEmpty(worldId))
            return LiveWorld.Empty(string.Empty);
        var sessions = Snapshot().Where(s => string.Equals(s.WorldId, worldId, StringComparison.Ordinal)).ToList();
        if (sessions.Count == 0)
            return LiveWorld.Empty(worldId);
        Sort(sessions, SessionSort.Friends);
        var friends = new List<FriendInfo>();
        foreach (var session in sessions)
        {
            foreach (var friend in session.Friends)
            {
                if (!friends.Any(f => f.UserId == friend.UserId))
                    friends.Add(friend);
            }
        }
        var pick = sessions.FirstOrDefault(s => s.Friends.Count > 0 && CanJoin(s) == JoinBlock.None)
            ?? sessions.Where(s => CanJoin(s) == JoinBlock.None).OrderByDescending(s => s.People).FirstOrDefault();
        return new LiveWorld(worldId, sessions, sessions.Sum(s => s.People), sessions.Sum(s => s.Capacity), friends, pick);
    }

    public static JoinBlock CanJoin(LiveSession session)
    {
        if (session == null)
            return JoinBlock.NoAddress;
        if (session.IsOpenHere)
            return JoinBlock.AlreadyHere;
        if (session.Entry.AllJoinUrls.Count == 0)
            return JoinBlock.NoAddress;
        if (!BuildIdentity.Matches(session.Entry.VersionHash))
            return JoinBlock.DifferentVersion;
        if (session.Mature && !AccountEmail.AgeFlag && !string.Equals(session.HostUserId, Client?.AccountUserId, StringComparison.Ordinal))
            return JoinBlock.NeedsAge;
        if (!session.HasSpace)
            return JoinBlock.Full;
        return JoinBlock.None;
    }

    public static async Task<LiveSession?> FindSessionAsync(string sessionId)
    {
        if (string.IsNullOrWhiteSpace(sessionId))
            return null;
        try
        {
            var browser = Browser();
            if (browser == null && Engine.Current?.WorldManager?.UserspaceWorld is { } userspace)
                browser = await PublishedWorldDoor.BrowserAsync(userspace).ConfigureAwait(false);
            if (browser == null)
                return null;
            var entry = await browser.FindSessionAsync(sessionId).ConfigureAwait(false);
            if (entry == null)
                return null;
            var friends = FriendsBySession(Engine.Current?.Social);
            var here = OpenHere();
            return new LiveSession(entry, friends.TryGetValue(entry.SessionId, out var inside) ? inside : NoFriends, PingTo(entry.Region),
                here.Mine.Contains(entry.SessionId), here.Open.Contains(entry.SessionId));
        }
        catch (Exception ex)
        {
            Logging.Logger.Warn($"WorldDirectory: session lookup failed - {ex.Message}");
            return null;
        }
    }

    private static bool Mentions(LiveSession session, string text)
    {
        bool Has(string? value) => !string.IsNullOrEmpty(value) && value.Contains(text, StringComparison.OrdinalIgnoreCase);
        return Has(session.Name) || Has(session.Description) || Has(session.HostName) || session.Tags.Any(Has)
            || (session.Published && Peek(session.WorldId) is { } world && (Has(world.Name) || Has(world.OwnerName)));
    }

    private static void Sort(List<LiveSession> sessions, SessionSort sort)
    {
        Comparison<LiveSession> busiest = static (a, b) => b.People != a.People ? b.People.CompareTo(a.People)
            : b.Friends.Count != a.Friends.Count ? b.Friends.Count.CompareTo(a.Friends.Count)
            : string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase);
        switch (sort)
        {
            case SessionSort.Newest:
                sessions.Sort((a, b) => (b.StartedUtc ?? DateTime.MinValue) != (a.StartedUtc ?? DateTime.MinValue)
                    ? (b.StartedUtc ?? DateTime.MinValue).CompareTo(a.StartedUtc ?? DateTime.MinValue) : busiest(a, b));
                break;
            case SessionSort.Friends:
                sessions.Sort((a, b) => b.Friends.Count != a.Friends.Count ? b.Friends.Count.CompareTo(a.Friends.Count) : busiest(a, b));
                break;
            case SessionSort.Nearest:
                sessions.Sort((a, b) => (a.PingMs ?? int.MaxValue) != (b.PingMs ?? int.MaxValue)
                    ? (a.PingMs ?? int.MaxValue).CompareTo(b.PingMs ?? int.MaxValue) : busiest(a, b));
                break;
            case SessionSort.Name:
                sessions.Sort(static (a, b) => string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase));
                break;
            default:
                sessions.Sort(busiest);
                break;
        }
    }

    private static List<LiveSession> Snapshot()
    {
        lock (SnapshotGate)
        {
            long now = Clock.ElapsedMilliseconds;
            if (now - _snapshotAt < SnapshotMs)
                return _snapshot;
            try
            {
                _snapshot = BuildSnapshot();
            }
            catch (Exception ex)
            {
                Logging.Logger.Warn($"WorldDirectory: reading the session list failed - {ex.Message}");
            }
            _snapshotAt = now;
            return _snapshot;
        }
    }

    private static List<LiveSession> BuildSnapshot()
    {
        var browser = Browser();
        var friends = FriendsBySession(Engine.Current?.Social);
        var here = OpenHere();
        var entries = new Dictionary<string, SessionListEntry>(StringComparer.OrdinalIgnoreCase);
        if (browser != null)
        {
            foreach (var entry in browser.GetSessions())
            {
                if (entry != null && !string.IsNullOrEmpty(entry.SessionId))
                    entries[entry.SessionId] = entry;
            }
        }
        foreach (var sessionId in friends.Keys)
        {
            if (!entries.ContainsKey(sessionId) && LookUpFriendSession(sessionId, browser) is { } found)
                entries[sessionId] = found;
        }
        foreach (var key in FriendLookups.Keys)
        {
            if (!friends.ContainsKey(key))
                FriendLookups.TryRemove(key, out _);
        }

        var list = new List<LiveSession>(entries.Count);
        foreach (var entry in entries.Values)
        {
            if (!BuildIdentity.Matches(entry.VersionHash))
                continue;
            list.Add(new LiveSession(entry, friends.TryGetValue(entry.SessionId, out var inside) ? inside : NoFriends, PingTo(entry.Region),
                here.Mine.Contains(entry.SessionId), here.Open.Contains(entry.SessionId)));
        }
        return list;
    }

    // a friend's Friends-only session never shows on the open list, it comes back by id under this sign-in
    private static SessionListEntry? LookUpFriendSession(string sessionId, SessionBrowser? browser)
    {
        var lookup = FriendLookups.GetOrAdd(sessionId, _ => new FriendLookup());
        if (browser != null && !lookup.Asking && DateTime.UtcNow - lookup.AskedAt >= FriendLookupEvery)
        {
            lookup.Asking = true;
            lookup.AskedAt = DateTime.UtcNow;
            _ = AskFriendSessionAsync(lookup, browser, sessionId);
        }
        return lookup.Entry;
    }

    private static async Task AskFriendSessionAsync(FriendLookup lookup, SessionBrowser browser, string sessionId)
    {
        try
        {
            lookup.Entry = await browser.FindSessionAsync(sessionId).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            Logging.Logger.Warn($"WorldDirectory: friend session lookup failed - {ex.Message}");
        }
        finally
        {
            lookup.Asking = false;
        }
        lock (SnapshotGate)
            _snapshotAt = -100_000;
        Bump();
    }

    private static Dictionary<string, List<FriendInfo>> FriendsBySession(ISocialService? social)
    {
        var bySession = new Dictionary<string, List<FriendInfo>>(StringComparer.OrdinalIgnoreCase);
        if (social == null)
            return bySession;
        foreach (var friend in social.Friends)
        {
            var presence = friend.Presence;
            if (presence == null || !presence.IsOnline || string.IsNullOrEmpty(presence.SessionId))
                continue;
            if (!bySession.TryGetValue(presence.SessionId!, out var list))
                bySession[presence.SessionId!] = list = new List<FriendInfo>(2);
            list.Add(friend);
        }
        return bySession;
    }

    private static (HashSet<string> Mine, HashSet<string> Open) OpenHere()
    {
        var mine = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var open = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var worlds = Engine.Current?.WorldManager?.Worlds;
        if (worlds == null)
            return (mine, open);
        for (int i = 0; i < worlds.Count; i++)
        {
            var world = worlds[i];
            if (world == null || world.IsDestroyed || world.IsUserspace)
                continue;
            var hosted = world.Session?.Metadata?.SessionId;
            if (world.IsAuthority && !string.IsNullOrEmpty(hosted))
                mine.Add(hosted);
            var id = world.SessionID?.Value;
            if (!string.IsNullOrEmpty(id))
                open.Add(id);
            if (!string.IsNullOrEmpty(hosted))
                open.Add(hosted);
        }
        return (mine, open);
    }

    // cheap fingerprint of what the shelves show, so Revision moves when the list does
    private static long SessionSignature()
    {
        long signature = 17;
        var browser = Browser();
        if (browser != null)
        {
            foreach (var entry in browser.GetSessions())
            {
                if (entry == null)
                    continue;
                signature = signature * 31 + StringComparer.OrdinalIgnoreCase.GetHashCode(entry.SessionId ?? string.Empty);
                signature = signature * 31 + entry.ActiveUsers * 257 + entry.MaxUsers;
                signature = signature * 31 + (entry.Name?.GetHashCode() ?? 0) + entry.Tags.Count;
                foreach (var tag in entry.Tags)
                    signature = signature * 31 + (tag?.GetHashCode() ?? 0);
            }
        }
        var social = Engine.Current?.Social;
        if (social != null)
        {
            foreach (var friend in social.Friends)
                signature = signature * 31 + (friend.Presence?.SessionId?.GetHashCode() ?? 0) + (friend.Presence?.IsOnline == true ? 1 : 0);
        }
        return signature;
    }
}
