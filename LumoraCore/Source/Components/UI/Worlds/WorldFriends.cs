// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Lumora.Core.Components.Network;
using Lumora.Core.Security.Integrity;
using Lumora.Core.Social;
using Lumora.Nexus.Cloud.Cdn;

namespace Lumora.Core.Components.UI.Worlds;

internal sealed class WorldFriends
{
    private static readonly TimeSpan AskEvery = TimeSpan.FromSeconds(20);
    private static readonly IReadOnlyList<FriendInfo> Nobody = Array.Empty<FriendInfo>();

    private sealed class Lookup
    {
        public volatile SessionListEntry? Entry;
        public volatile bool Asking;
        public volatile bool Answered;
        public DateTime AskedAt = DateTime.MinValue;
    }

    private readonly Dictionary<string, List<FriendInfo>> _bySession = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<FriendInfo> _noSession = new();
    private readonly HashSet<string> _placed = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _waiting = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, Lookup> _lookups = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<string> _gone = new();

    public bool SignedIn { get; private set; }

    public readonly List<FriendInfo> Elsewhere = new();

    public IEnumerable<string> Sessions => _bySession.Keys;

    public void Collect(ISocialService? social)
    {
        SignedIn = social?.SelfId != null;
        _bySession.Clear();
        _noSession.Clear();
        _placed.Clear();
        _waiting.Clear();
        Elsewhere.Clear();
        if (social != null)
        {
            foreach (var friend in social.Friends)
            {
                var presence = friend.Presence;
                if (presence == null || !presence.IsOnline)
                    continue;
                if (!string.IsNullOrEmpty(presence.SessionId))
                {
                    if (!_bySession.TryGetValue(presence.SessionId!, out var list))
                        _bySession[presence.SessionId!] = list = new List<FriendInfo>(2);
                    list.Add(friend);
                }
                else if (presence.IsPrivate || !string.IsNullOrEmpty(presence.WorldName))
                {
                    _noSession.Add(friend);
                }
            }
        }

        _gone.Clear();
        foreach (var key in _lookups.Keys)
        {
            if (!_bySession.ContainsKey(key))
                _gone.Add(key);
        }
        foreach (var key in _gone)
            _lookups.Remove(key);
    }

    public IReadOnlyList<FriendInfo> In(string? sessionId)
        => sessionId != null && _bySession.TryGetValue(sessionId, out var list) ? list : Nobody;

    // session has a card, the friends in it go on the card
    public void Place(string? sessionId)
    {
        if (sessionId != null && _bySession.ContainsKey(sessionId))
            _placed.Add(sessionId);
    }

    public bool IsPlaced(string sessionId) => _placed.Contains(sessionId);

    // re-queried, name and head count move and the result can change once the hosts are friends
    // landed runs off the update
    public SessionListEntry? LookUp(string sessionId, SessionBrowser? browser, Action landed)
    {
        if (!_lookups.TryGetValue(sessionId, out var lookup))
            _lookups[sessionId] = lookup = new Lookup();
        if (browser != null && !lookup.Asking && DateTime.UtcNow - lookup.AskedAt >= AskEvery)
        {
            lookup.Asking = true;
            lookup.AskedAt = DateTime.UtcNow;
            _ = AskAsync(lookup, browser, sessionId, landed);
        }
        if (!lookup.Answered)
            _waiting.Add(sessionId);
        var entry = lookup.Entry;
        return entry != null && entry.JoinUrl != null && BuildIdentity.Matches(entry.VersionHash) ? entry : null;
    }

    private static async Task AskAsync(Lookup lookup, SessionBrowser browser, string sessionId, Action landed)
    {
        SessionListEntry? entry = null;
        try
        {
            entry = await browser.FindSessionAsync(sessionId).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            Lumora.Core.Logging.Logger.Warn($"WorldFriends: session lookup failed - {ex.Message}");
        }
        lookup.Entry = entry;
        lookup.Answered = true;
        lookup.Asking = false;
        landed();
    }

    public void Finish()
    {
        foreach (var pair in _bySession)
        {
            if (!_placed.Contains(pair.Key) && !_waiting.Contains(pair.Key))
                Elsewhere.AddRange(pair.Value);
        }
        Elsewhere.AddRange(_noSession);
        Elsewhere.Sort(static (a, b) => string.Compare(a.Username, b.Username, StringComparison.OrdinalIgnoreCase));
    }
}
