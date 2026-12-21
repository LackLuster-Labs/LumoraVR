// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading.Tasks;
using Lumora.Core.Components.UI.Worlds;
using Lumora.Core.Localization;
using Lumora.Core.WorldBrowsing;
using Lumora.Nexus.Cloud.Cdn;

namespace Lumora.Core.Components.UI;

// keeps each list as it was read, so switching between them asks WorldDirectory for nothing again
internal sealed partial class QuickWorldFeed
{
    public enum List
    {
        Open,
        Popular,
        New,
        Saved,
        Been,
        Mine,
        Found,
        // open on this machine, only the big dash lists them
        Here,
    }

    public enum State
    {
        Ready,
        Loading,
        Offline,
        Empty,
        SignedOut,
    }

    public const int PageSize = 24;
    private const int Lists = 8;
    // a list older than this is read again the next time its opened, never while its on screen
    private const long StaleMs = 5 * 60_000;
    private const long RetryMs = 15_000;
    private const long TypingPauseMs = 400;
    private const long SettleMs = 100;

    public readonly QuickPictures Pictures;

    private static readonly Stopwatch Clock = Stopwatch.StartNew();
    private readonly ConcurrentQueue<Action> _landed = new();
    private readonly Paged _popular;
    private readonly Paged _newest;
    private readonly Paged _mine;
    private Paged? _found;
    private readonly List<QuickWorldEntry>?[] _built = new List<QuickWorldEntry>?[Lists];
    private readonly int[] _builtAt = new int[Lists];
    private readonly List<string> _openOrder = new();
    private readonly HashSet<string> _savedAsked = new(StringComparer.Ordinal);
    private readonly HashSet<string> _savedGone = new(StringComparer.Ordinal);
    private Dictionary<string, List<LiveSession>>? _live;
    private int _liveAt = -1;
    private bool _savedAsking;
    private int _savedWanted = PageSize;
    private string _text = string.Empty;
    private long _askTextAt = -1;
    private int _version;
    private int _revision = -1;
    private long _settledAt = -SettleMs;
    private string? _account;
    private bool _ageFlag;
    private string _locale = string.Empty;
    private List _shown = List.Open;

    public QuickWorldFeed(Slot host, WorldFilter? filter = null)
    {
        Filter = filter;
        Pictures = new QuickPictures(host.AddSlot("WorldPictures"));
        _popular = new Paged(this, page => WorldDirectory.PopularAsync(page, PageSize));
        _newest = new Paged(this, page => WorldDirectory.NewestAsync(page, PageSize));
        _mine = new Paged(this, page => WorldDirectory.MineAsync(page, PageSize));
        _account = WorldDirectory.Client?.AccountUserId;
        _ageFlag = AccountEmail.AgeFlag;
    }

    public static QuickWorldFeed? Of(Dashboard dash)
        => dash is { Simple: true, Quick: { } menu } ? menu.WorldFeed : QuickActions.Screen<WorldsScreen>(dash)?.Feed ?? dash.Quick?.WorldFeed;

    public bool SignedIn => WorldDirectory.SignedIn;

    // also true while the session list hasnt been asked yet
    public bool Reachable => WorldDirectory.DirectoryReachable || !WorldDirectory.SessionsAnswered;

    public string SearchText => _text;

    // poll it a few times a second and redraw when it changed, reading it also applies the answers that came in
    public int Version
    {
        get
        {
            Settle();
            return _version;
        }
    }

    public void Wake() => WorldDirectory.Wake();

    private void Settle()
    {
        long now = Clock.ElapsedMilliseconds;
        if (now - _settledAt < SettleMs)
            return;
        _settledAt = now;
        bool moved = false;
        int revision = WorldDirectory.Revision;
        if (revision != _revision)
        {
            _revision = revision;
            moved = true;
        }
        // the list texts are built here, so a language change has to rebuild them
        if (_locale != LocaleManager.CurrentLocale)
        {
            _locale = LocaleManager.CurrentLocale;
            moved = true;
        }
        var account = WorldDirectory.Client?.AccountUserId;
        if (!string.Equals(account, _account, StringComparison.Ordinal))
        {
            _account = account;
            _mine.Forget();
            _savedAsked.Clear();
            _savedGone.Clear();
            _savedAsking = false;
            _savedWanted = PageSize;
            moved = true;
        }
        // these two leave out worlds that need a verified age
        if (_ageFlag != AccountEmail.AgeFlag)
        {
            _ageFlag = AccountEmail.AgeFlag;
            _popular.Forget();
            _newest.Forget();
            moved = true;
        }
        while (_landed.TryDequeue(out var land))
        {
            land();
            moved = true;
        }
        // retries by itself once the network is back
        if (Ailing(_shown))
            Read(_shown);
        if (_askTextAt >= 0 && now >= _askTextAt)
        {
            AskText();
            moved = true;
        }
        if (moved)
            _version++;
    }

    // call when a list is opened, true = it was stale and gets read again from the top
    public bool Show(List list)
    {
        _shown = list;
        if (list == List.Open)
        {
            // sorted by people when its opened, after that the order stays put while its on screen
            _openOrder.Clear();
            _builtAt[(int)List.Open] = -1;
        }
        return Read(list);
    }

    private bool Ailing(List list) => list switch
    {
        List.Popular => _popular.Ailing,
        List.New => _newest.Ailing,
        List.Mine => SignedIn && (_mine.Ailing || WorldDirectory.SavesFailed),
        _ => false,
    };

    private bool Read(List list)
    {
        switch (list)
        {
            case List.Popular:
                return _popular.Want();
            case List.New:
                return _newest.Want();
            case List.Saved:
                AskSaved();
                return false;
            case List.Mine when SignedIn:
                WorldDirectory.EnsureSaves();
                return _mine.Want();
            default:
                return false;
        }
    }

    // manual refresh, starts from the top even when the list is fresh
    public void Again(List list)
    {
        switch (list)
        {
            case List.Popular:
                _popular.First();
                break;
            case List.New:
                _newest.First();
                break;
            case List.Mine when SignedIn:
                _mine.First();
                WorldDirectory.EnsureSaves();
                break;
            case List.Found when Finding:
                AskText();
                break;
            default:
                WorldDirectory.Refresh();
                break;
        }
        _version++;
    }

    public bool HasMore(List list) => list switch
    {
        List.Popular => _popular.More,
        List.New => _newest.More,
        List.Mine => SignedIn && _mine.More,
        List.Found => _found?.More == true,
        List.Saved => SignedIn && _savedWanted < SavedIds().Count,
        _ => false,
    };

    // call when the last row comes into view
    public void Further(List list)
    {
        switch (list)
        {
            case List.Popular:
                _popular.Further();
                break;
            case List.New:
                _newest.Further();
                break;
            case List.Mine:
                _mine.Further();
                break;
            case List.Found:
                _found?.Further();
                break;
            case List.Saved:
                if (_savedAsking || _savedWanted >= SavedIds().Count)
                    return;
                _savedWanted += PageSize;
                _version++;
                AskSaved();
                break;
        }
    }

    public IReadOnlyList<QuickWorldEntry> Entries(List list)
    {
        int at = (int)list;
        if (_built[at] is { } held && _builtAt[at] == _version)
            return held;
        var built = list switch
        {
            List.Open => OpenNow(),
            List.Popular => FromPages(_popular),
            List.New => FromPages(_newest),
            List.Saved => Saved(),
            List.Been => Been(),
            List.Mine => Mine(),
            List.Here => HereSource?.Invoke() ?? new List<QuickWorldEntry>(),
            _ => Filter != null ? FoundFiltered() : Found(),
        };
        _built[at] = built;
        _builtAt[at] = _version;
        return built;
    }

    public State StateOf(List list)
    {
        if (list is List.Saved or List.Been or List.Mine && !SignedIn)
            return State.SignedOut;
        if (Entries(list).Count > 0)
            return State.Ready;
        return list switch
        {
            List.Open => WorldDirectory.DirectoryReachable ? WorldDirectory.SessionsAnswered ? State.Empty : State.Loading
                : WorldDirectory.SessionsAnswered ? State.Offline : State.Loading,
            List.Popular => Of(_popular),
            List.New => Of(_newest),
            List.Saved => _savedAsking ? State.Loading : Of(WorldDirectory.ListsRead, WorldDirectory.ListsFailed),
            List.Been => Of(WorldDirectory.RecentsRead, WorldDirectory.RecentsFailed),
            List.Here => State.Empty,
            List.Mine => _mine.Error != null || WorldDirectory.SavesFailed ? State.Offline
                : _mine.Answered && WorldDirectory.SavesRead ? State.Empty : State.Loading,
            _ => _askTextAt >= 0 || _found == null ? State.Loading : Of(_found),
        };
    }

    private static State Of(Paged pages)
        => pages.Asking ? State.Loading : pages.Error != null ? State.Offline : pages.Answered ? State.Empty : State.Loading;

    private static State Of(bool read, bool failed) => read ? State.Empty : failed ? State.Offline : State.Loading;

    // null = not known yet
    public int? CountOf(List list) => list switch
    {
        List.Open => Entries(List.Open).Count,
        List.Saved => SignedIn && WorldDirectory.ListsRead ? SavedIds(all: true).Count : null,
        List.Here => Entries(List.Here).Count,
        List.Been => SignedIn && WorldDirectory.RecentsRead ? Entries(List.Been).Count : null,
        List.Mine => SignedIn && _mine.Answered && WorldDirectory.SavesRead ? (int)_mine.Total + WorldDirectory.Saves.Count : null,
        _ => null,
    };

    public void Type(string text)
    {
        text = text.Trim();
        if (string.Equals(text, _text, StringComparison.Ordinal))
            return;
        _text = text;
        _found?.Forget();
        _found = null;
        _askTextAt = Finding ? Clock.ElapsedMilliseconds + TypingPauseMs : -1;
        _version++;
    }

    public void SearchNow()
    {
        if (!Finding || _askTextAt < 0)
            return;
        AskText();
        _version++;
    }

    private void AskText()
    {
        WantOwn();
        _askTextAt = -1;
        string text = _text;
        _found?.Forget();
        _found = Filter != null ? Filtered(text) : new Paged(this, page => WorldDirectory.SearchAsync(new WorldQuery { Text = text, Page = page, PageSize = PageSize }));
        _found.First();
    }

    // answers land on a worker and are applied by the next read of Version

    private async Task Land(Task<WorldPage> asking, Func<WorldPage, bool> wanted, Action<WorldPage> take)
    {
        WorldPage page;
        try
        {
            page = await asking.ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            Logging.Logger.Warn($"QuickWorldFeed: world list read failed - {ex.Message}");
            page = WorldPage.Failed("unreachable");
        }
        _landed.Enqueue(() =>
        {
            if (wanted(page))
                take(page);
        });
    }

    private static List<QuickWorldEntry> Group(IReadOnlyList<LiveSession> sessions)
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
        list.Sort(static (a, b) => b.People.CompareTo(a.People));
        return list;
    }

    // sessions you're in stay on the list like the rest, the You're in line over it is extra - xlinka
    private List<QuickWorldEntry> OpenNow()
    {
        var found = Group(WorldDirectory.Sessions(new SessionFilter { IncludeOpenHere = true, Sort = SessionSort.Busiest }));
        var byKey = new Dictionary<string, QuickWorldEntry>(StringComparer.Ordinal);
        foreach (var entry in found)
            byKey[entry.Key] = entry;
        _openOrder.RemoveAll(key => !byKey.ContainsKey(key));
        var placed = new HashSet<string>(_openOrder, StringComparer.Ordinal);
        foreach (var entry in found)
        {
            if (placed.Add(entry.Key))
                _openOrder.Add(entry.Key);
        }
        var list = new List<QuickWorldEntry>(_openOrder.Count);
        foreach (var key in _openOrder)
            list.Add(byKey[key]);
        return list;
    }

    private List<QuickWorldEntry> FromPages(Paged pages)
    {
        var list = new List<QuickWorldEntry>(pages.Worlds.Count);
        foreach (var world in pages.Worlds)
            list.Add(Live(QuickWorldEntry.FromWorld(WorldDirectory.Peek(world.Id) ?? world)));
        return list;
    }

    // live worlds matching the words first, then published ones the search found
    private List<QuickWorldEntry> Found()
    {
        var list = new List<QuickWorldEntry>();
        if (_text.Length == 0)
            return list;
        list.AddRange(Group(WorldDirectory.Sessions(new SessionFilter { Text = _text, IncludeOpenHere = true, Sort = SessionSort.Busiest })));
        if (_found == null)
            return list;
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var entry in list)
            seen.Add(entry.Key);
        foreach (var world in _found.Worlds)
        {
            if (seen.Add(world.Id))
                list.Add(Live(QuickWorldEntry.FromWorld(WorldDirectory.Peek(world.Id) ?? world)));
        }
        return list;
    }

    private List<string> SavedIds(bool all = false)
    {
        var ids = new List<string>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var saved in WorldDirectory.Lists)
        {
            if (!all && _savedPick != null && saved.Id != _savedPick)
                continue;
            foreach (var id in saved.WorldIds)
            {
                if (!_savedGone.Contains(id) && seen.Add(id))
                    ids.Add(id);
            }
        }
        return ids;
    }

    private List<QuickWorldEntry> Saved()
    {
        var list = new List<QuickWorldEntry>();
        if (!SignedIn)
            return list;
        foreach (var id in SavedIds())
        {
            if (list.Count >= _savedWanted)
                break;
            if (WorldDirectory.Peek(id) is { } world)
                list.Add(Live(QuickWorldEntry.FromWorld(world)));
        }
        return list;
    }

    // a saved list only holds ids, its worlds are fetched a page at a time and not one by one
    private void AskSaved()
    {
        if (_savedAsking || !SignedIn)
            return;
        int walked = 0;
        foreach (var saved in WorldDirectory.Lists)
        {
            if (_savedPick != null && saved.Id != _savedPick)
                continue;
            for (int from = 0; from < saved.WorldIds.Count && walked < _savedWanted; from += PageSize)
            {
                int to = System.Math.Min(saved.WorldIds.Count, from + PageSize);
                bool missing = false;
                for (int i = from; i < to; i++)
                {
                    string id = saved.WorldIds[i];
                    missing |= WorldDirectory.Peek(id) == null && !_savedGone.Contains(id) && WorldDirectory.RefusalOf(id) == null;
                }
                walked += to - from;
                int page = from / PageSize + 1;
                if (!missing || !_savedAsked.Add(saved.Id + "|" + page + "|" + saved.WorldIds[from]))
                    continue;
                _savedAsking = true;
                _ = Land(WorldDirectory.ListWorldsAsync(saved.Id, page, PageSize), _ => true, answer =>
                {
                    _savedAsking = false;
                    foreach (var id in answer.Unavailable)
                        _savedGone.Add(id);
                    if (answer.Ok)
                        AskSaved();
                });
                return;
            }
        }
    }

    private List<QuickWorldEntry> Been()
    {
        var list = new List<QuickWorldEntry>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        if (!SignedIn)
            return list;
        foreach (var visit in WorldDirectory.Recents)
        {
            var entry = QuickWorldEntry.FromRecent(visit);
            if (seen.Add(entry.Key))
                list.Add(Live(entry));
        }
        return list;
    }

    // plain saves only get added after the last published page, so rows already in view never move down - xlinka
    private List<QuickWorldEntry> Mine()
    {
        var list = FromPages(_mine);
        if (_mine.Answered && !_mine.More)
        {
            foreach (var save in WorldDirectory.Saves)
                list.Add(QuickWorldEntry.FromSave(save));
        }
        return list;
    }

    public List<QuickWorldEntry> GoBackTo(int most)
    {
        var list = new List<QuickWorldEntry>();
        foreach (var entry in Entries(List.Been))
        {
            if (list.Count >= most)
                break;
            if (entry.Published || entry.Sessions.Count > 0)
                list.Add(entry);
        }
        return list;
    }

    public QuickWorldEntry FromPin(QuickPins.Pin pin)
    {
        if (pin.Id.StartsWith(QuickWorldEntry.SaveKey, StringComparison.Ordinal))
        {
            string itemId = pin.Id.Substring(QuickWorldEntry.SaveKey.Length);
            foreach (var save in WorldDirectory.Saves)
            {
                if (string.Equals(save.Id, itemId, StringComparison.Ordinal))
                    return QuickWorldEntry.FromSave(save);
            }
            return new QuickWorldEntry { Key = pin.Id, ItemId = itemId, ItemFolder = Inventory.Root, Name = pin.Name, PictureHash = pin.Picture };
        }
        return WorldDirectory.Known(pin.Id) is { } world
            ? Live(QuickWorldEntry.FromWorld(world))
            : Live(new QuickWorldEntry { Key = pin.Id, WorldId = pin.Id, Name = pin.Name, PictureHash = pin.Picture });
    }

    // a world only known from a session is still missing its record, so ask for it once a card comes into view
    public static void Need(QuickWorldEntry entry)
    {
        if (entry.Published && entry.Record == null)
            WorldDirectory.Known(entry.WorldId!);
    }

    // fresh copy of one world for its page, the record and every session it has now
    public QuickWorldEntry Reread(QuickWorldEntry held)
    {
        if (held.IsSave || held.Template != null || held.Open != null)
            return held;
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
                PictureInline = held.PictureInline,
                Mature = held.Mature,
                Platform = held.Platform,
                Visits = held.Visits,
                Record = held.Record,
            };
            entry.Labels.AddRange(held.Labels);
        }
        entry.Recent = held.Recent;
        return Live(entry);
    }

    private Dictionary<string, List<LiveSession>> LiveNow()
    {
        if (_live != null && _liveAt == _version)
            return _live;
        var live = new Dictionary<string, List<LiveSession>>(StringComparer.Ordinal);
        void Add(string key, LiveSession session)
        {
            if (key.Length == 0)
                return;
            if (!live.TryGetValue(key, out var list))
                live[key] = list = new List<LiveSession>(1);
            list.Add(session);
        }
        foreach (var session in WorldDirectory.Sessions(new SessionFilter { IncludeOpenHere = true, Sort = SessionSort.Busiest }))
        {
            string key = QuickWorldEntry.KeyOf(session);
            Add(key, session);
            if (session.WorldId != key)
                Add(session.WorldId, session);
            Add("s:" + session.SessionId, session);
        }
        _live = live;
        _liveAt = _version;
        return live;
    }

    private QuickWorldEntry Live(QuickWorldEntry entry)
    {
        var live = LiveNow();
        if (live.TryGetValue(entry.WorldId ?? entry.Key, out var sessions))
            entry.Attach(sessions);
        if (entry.Recent?.SessionId is { Length: > 0 } last && live.TryGetValue("s:" + last, out var same))
            entry.Attach(same);
        if (string.IsNullOrEmpty(entry.PictureHash) && string.IsNullOrEmpty(entry.PictureUrl))
        {
            foreach (var session in entry.Sessions)
            {
                if (!string.IsNullOrEmpty(session.ThumbnailUrl))
                {
                    entry.PictureUrl = session.ThumbnailUrl;
                    break;
                }
                entry.PictureInline ??= string.IsNullOrEmpty(session.ThumbnailBase64) ? null : session.ThumbnailBase64;
            }
        }
        return entry;
    }
}
