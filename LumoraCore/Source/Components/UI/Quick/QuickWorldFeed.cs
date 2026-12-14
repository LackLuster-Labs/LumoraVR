// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Lumora.Core.WorldBrowsing;
using Lumora.Nexus.Cloud.Cdn;

namespace Lumora.Core.Components.UI;

// the simple browser's view of the world directory. every read goes through WorldDirectory, this only groups
// sessions into worlds and holds the async answers until the page's next update draws them
internal sealed class QuickWorldFeed
{
    public const int ShelfSize = 12;
    public const int SearchSize = 24;
    private const float PopularAge = 60f;
    private const float SearchPause = 0.4f;

    public readonly QuickPictures Pictures;
    public readonly PeoplePictureCache Faces;

    private readonly object _gate = new();
    private int _revision = -1;
    private float _popularAge = float.MaxValue;
    private bool _popularAsking;
    private WorldPage? _popular;
    private string _searchText = string.Empty;
    private float _searchWait = -1f;
    private int _searchAsk;
    private WorldPage? _search;
    private string _searchFor = string.Empty;
    private bool _landed;

    public QuickWorldFeed(Slot host)
    {
        Pictures = new QuickPictures(host.AddSlot("WorldPictures"));
        Faces = new PeoplePictureCache(host.AddSlot("WorldFaces"));
    }

    public bool SignedIn => WorldDirectory.SignedIn;
    public bool Reachable => WorldDirectory.DirectoryReachable;
    public bool PopularAsked => _popular != null;
    public string? PopularError => _popular?.Error;
    public string SearchText => _searchText;
    public bool Searching => _searchText.Length > 0 && (_searchWait >= 0f || !string.Equals(_searchFor, _searchText, StringComparison.Ordinal));
    public string? SearchError => _search?.Error;

    public void Wake()
    {
        WorldDirectory.Wake();
        if (_popularAge >= PopularAge)
            AskPopular();
    }

    public void Refresh()
    {
        WorldDirectory.Refresh();
        AskPopular();
        if (_searchText.Length > 0)
            AskSearch(_searchText);
    }

    // true when something the shelves show moved since the last call
    public bool Tick(float delta)
    {
        bool changed = false;
        _popularAge += delta;
        if (_popularAge >= PopularAge && !_popularAsking)
            AskPopular();
        if (_searchWait >= 0f)
        {
            _searchWait -= delta;
            if (_searchWait < 0f)
                AskSearch(_searchText);
        }
        int revision = WorldDirectory.Revision;
        if (revision != _revision)
        {
            _revision = revision;
            changed = true;
        }
        lock (_gate)
        {
            if (_landed)
            {
                _landed = false;
                changed = true;
            }
        }
        if (Faces.Settle())
            changed = true;
        return changed;
    }

    public void Type(string text)
    {
        text = text.Trim();
        if (string.Equals(text, _searchText, StringComparison.Ordinal))
            return;
        _searchText = text;
        _searchWait = text.Length == 0 ? -1f : SearchPause;
        if (text.Length == 0)
        {
            _search = null;
            _searchFor = string.Empty;
        }
    }

    public void SearchNow()
    {
        if (_searchText.Length == 0)
            return;
        _searchWait = -1f;
        AskSearch(_searchText);
    }

    private void AskPopular()
    {
        _popularAge = 0f;
        _popularAsking = true;
        _ = Land(WorldDirectory.PopularAsync(1, ShelfSize), page =>
        {
            _popular = page;
            _popularAsking = false;
        }, () => _popularAsking = false);
    }

    private void AskSearch(string text)
    {
        int ask = ++_searchAsk;
        _ = Land(WorldDirectory.SearchAsync(new WorldQuery { Text = text, PageSize = SearchSize }), page =>
        {
            // an answer for words typed over since is dropped
            if (ask != _searchAsk)
                return;
            _search = page;
            _searchFor = text;
        }, null);
    }

    private async Task Land(Task<WorldPage> asking, Action<WorldPage> keep, Action? failed)
    {
        try
        {
            var page = await asking.ConfigureAwait(false);
            lock (_gate)
            {
                keep(page);
                _landed = true;
            }
        }
        catch (Exception ex)
        {
            Lumora.Core.Logging.Logger.Warn($"QuickWorldFeed: world list read failed - {ex.Message}");
            lock (_gate)
            {
                failed?.Invoke();
                _landed = true;
            }
        }
    }

    public List<QuickWorldEntry> FriendShelf() => Group(WorldDirectory.FriendSessions(), ShelfSize, byPeople: false);

    public List<QuickWorldEntry> NowShelf()
        => Group(WorldDirectory.Sessions(new SessionFilter { Sort = SessionSort.Busiest }), ShelfSize, byPeople: true);

    public List<QuickWorldEntry> PopularShelf()
    {
        var list = new List<QuickWorldEntry>();
        WorldPage? page;
        lock (_gate)
            page = _popular;
        if (page?.Items == null)
            return list;
        foreach (var world in page.Items)
            list.Add(Live(QuickWorldEntry.FromWorld(world)));
        return list;
    }

    public List<QuickWorldEntry> SavedShelf()
    {
        var list = new List<QuickWorldEntry>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var saved in WorldDirectory.Lists)
        {
            foreach (var id in saved.WorldIds)
            {
                if (list.Count >= ShelfSize * 2)
                    return list;
                if (!seen.Add(id))
                    continue;
                // not read yet: Cached starts the read and the revision bump brings it in
                if (WorldDirectory.Cached(id) is { } world)
                    list.Add(Live(QuickWorldEntry.FromWorld(world)));
            }
        }
        return list;
    }

    public List<QuickWorldEntry> RecentShelf()
    {
        var list = new List<QuickWorldEntry>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var visit in WorldDirectory.Recents)
        {
            if (list.Count >= ShelfSize)
                break;
            var entry = QuickWorldEntry.FromRecent(visit);
            if (!seen.Add(entry.Key))
                continue;
            list.Add(Live(entry));
        }
        return list;
    }

    // live worlds matching the words first, then published ones the search found
    public List<QuickWorldEntry> Results()
    {
        var list = new List<QuickWorldEntry>();
        if (_searchText.Length == 0)
            return list;
        list.AddRange(Group(WorldDirectory.Sessions(new SessionFilter { Text = _searchText, Sort = SessionSort.Busiest }), SearchSize, byPeople: true));
        WorldPage? page;
        lock (_gate)
            page = string.Equals(_searchFor, _searchText, StringComparison.Ordinal) ? _search : null;
        if (page?.Items == null)
            return list;
        foreach (var world in page.Items)
        {
            if (list.Count >= SearchSize)
                break;
            if (list.Exists(e => string.Equals(e.Key, world.Id, StringComparison.Ordinal)))
                continue;
            list.Add(Live(QuickWorldEntry.FromWorld(world)));
        }
        return list;
    }

    // fresh copy of one world for its page, the record and every session it has now
    public QuickWorldEntry Reread(QuickWorldEntry held)
    {
        QuickWorldEntry entry;
        if (held.Published && WorldDirectory.Cached(held.WorldId!) is { } world)
            entry = QuickWorldEntry.FromWorld(world);
        else
        {
            entry = new QuickWorldEntry
            {
                Key = held.Key,
                WorldId = held.WorldId,
                Name = held.Name,
                Creator = held.Creator,
                Description = held.Description,
                PictureHash = held.PictureHash,
                PictureUrl = held.PictureUrl,
                Mature = held.Mature,
                Platform = held.Platform,
                Visits = held.Visits,
                Record = held.Record,
            };
            entry.Labels.AddRange(held.Labels);
        }
        entry.Recent = held.Recent;
        if (held.WorldId != null)
            Live(entry);
        else
        {
            foreach (var session in WorldDirectory.Sessions(new SessionFilter { IncludeOpenHere = true }))
            {
                if (string.Equals(QuickWorldEntry.KeyOf(session), held.Key, StringComparison.Ordinal))
                    entry.Sessions.Add(session);
            }
        }
        return entry;
    }

    private static QuickWorldEntry Live(QuickWorldEntry entry)
    {
        if (string.IsNullOrEmpty(entry.WorldId))
            return entry;
        var live = WorldDirectory.LiveOf(entry.WorldId!);
        entry.Attach(live.Sessions);
        if (entry.Recent == null && string.IsNullOrEmpty(entry.PictureHash) && string.IsNullOrEmpty(entry.PictureUrl))
        {
            foreach (var session in live.Sessions)
            {
                if (!string.IsNullOrEmpty(session.ThumbnailUrl))
                {
                    entry.PictureUrl = session.ThumbnailUrl;
                    break;
                }
            }
        }
        return entry;
    }

    // one card per world, sessions of the same world fold into it
    private static List<QuickWorldEntry> Group(IReadOnlyList<LiveSession> sessions, int max, bool byPeople)
    {
        var list = new List<QuickWorldEntry>();
        var byKey = new Dictionary<string, QuickWorldEntry>(StringComparer.Ordinal);
        foreach (var session in sessions)
        {
            string key = QuickWorldEntry.KeyOf(session);
            if (byKey.TryGetValue(key, out var held))
            {
                held.Attach(new[] { session });
                continue;
            }
            var entry = QuickWorldEntry.FromSession(session);
            byKey[key] = entry;
            list.Add(entry);
        }
        if (byPeople)
            list.Sort((a, b) => b.People.CompareTo(a.People));
        if (list.Count > max)
            list.RemoveRange(max, list.Count - max);
        return list;
    }
}
