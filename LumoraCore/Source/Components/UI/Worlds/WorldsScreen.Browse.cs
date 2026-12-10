// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Helio.UI;
using Helio.UI.Layout;
using Lumora.Core.Components.UI.Worlds;
using Lumora.Core.Localization;
using Lumora.Core.WorldBrowsing;
using Lumora.Nexus.Cloud.Cdn;

namespace Lumora.Core.Components.UI;

// the front page. shelves top to bottom, where friends are, what's going on now by what it's for (busiest first),
// featured, popular lately, new, each of your lists, where you were. a shelf with nothing in it isn't drawn
public sealed partial class WorldsScreen
{
    private const int ShelfFetch = 12;
    private const float ShelfAskEvery = 90f;
    private const int NowShelvesMost = 5;
    private const int ListShelvesMost = 4;

    private static readonly LocaleText FriendsShelf = "Worlds.Shelf.Friends".AsLocale("Where your friends are");
    private static readonly LocaleText NowShelf = "Worlds.Shelf.Now".AsLocale("Going on now");
    private static readonly LocaleText FeaturedShelf = "Worlds.Shelf.Featured".AsLocale("Featured");
    private static readonly LocaleText PopularShelf = "Worlds.Shelf.Popular".AsLocale("Popular lately");
    private static readonly LocaleText NewShelf = "Worlds.Shelf.New".AsLocale("New worlds");
    private static readonly LocaleText RecentShelf = "Worlds.Shelf.Recent".AsLocale("Where you've been");
    private static readonly LocaleText BrowseEmpty = "Worlds.Browse.Empty".AsLocale("Nothing to show yet. Start a world with + New World, or check your connection.");
    private static readonly LocaleText JoinWord = "Worlds.Card.Join".AsLocale("Join");
    private static readonly LocaleText RejoinWord = "Worlds.Card.Rejoin".AsLocale("Rejoin");
    private static readonly LocaleText RecentGone = "Worlds.Recent.Gone".AsLocale("That session has ended. Here is its world.");
    private static readonly LocaleText RecentNoWorld = "Worlds.Recent.NoWorld".AsLocale("That session has ended and its world isn't published.");

    private static LocaleText NowSub(int people, int sessions) => "Worlds.Shelf.NowSub".AsLocale(
        "{0, plural, one {# person} other {# people}} in {1, plural, one {# session} other {# sessions}}", people, sessions);
    private static LocaleText CountSub(int count) => "Worlds.Shelf.Count".AsLocale("{0, plural, one {# world} other {# worlds}}", count);
    private static LocaleText FriendsSub(int count) => "Worlds.Shelf.FriendsSub".AsLocale("{0, plural, one {# session with friends in it} other {# sessions with friends in them}}", count);
    private static LocaleText ListShelf(string name) => "Worlds.Shelf.List".AsLocale("Saved · {0}", name);
    private static LocaleText HostSession(string host) => "Worlds.Card.HostSession".AsLocale("{0}'s session", host);
    private static LocaleText By(string owner) => "Worlds.Published.By".AsLocale("by {0}", owner);
    private static LocaleText Here(int people) => "Worlds.Published.Here".AsLocale("{0} here", people);
    private static LocaleText Visits(long visits) => "Worlds.Card.Visits".AsLocale("{0, plural, one {# visit} other {# visits}}", visits);
    private static LocaleText Fullness(int people, int capacity) => "Worlds.Card.Fullness".AsLocale("{0}/{1}", people, capacity);

    private Slot _browsePage = null!;
    private Slot _browseContent = null!;
    private ScrollContentSizer _browseSizer = null!;
    private DashScrollbar _browseBar = null!;
    private OpenWorldsBand _openBand = null!;
    private WorldShelf _friendsShelf = null!;
    private FriendElsewhereBand _elsewhere = null!;
    private readonly List<WorldShelf> _nowShelves = new();
    private WorldShelf _featuredShelf = null!;
    private WorldShelf _popularShelf = null!;
    private WorldShelf _newShelf = null!;
    private readonly List<WorldShelf> _listShelves = new();
    private WorldShelf _recentShelf = null!;
    private Slot _browseEmpty = null!;
    private float _browseWidth;
    private int _columns = 4;

    private IReadOnlyList<PublishedWorldInfo> _featured = Array.Empty<PublishedWorldInfo>();
    private IReadOnlyList<PublishedWorldInfo> _popular = Array.Empty<PublishedWorldInfo>();
    private IReadOnlyList<PublishedWorldInfo> _newest = Array.Empty<PublishedWorldInfo>();
    private float _shelvesAskedAgo = ShelfAskEvery;
    private int _shelfTicket;

    private void BuildBrowsePage(Slot pages)
    {
        _browsePage = BrowserParts.Child(pages, "Browse");
        var body = ScrollBody(_browsePage);
        _browseContent = body.Content;
        _browseSizer = body.Sizer;
        _browseBar = body.Bar;

        _openBand = new OpenWorldsBand(_parts, _browseContent);
        _openBand.Open = OpenKey;
        _openBand.ShowAll = () => SelectPlace(Place.Open);

        _friendsShelf = Shelf("friends");
        _elsewhere = new FriendElsewhereBand(_parts, _browseContent, _faces) { Join = JoinFriend };
        for (int i = 0; i < NowShelvesMost; i++)
            _nowShelves.Add(Shelf("now" + i));
        _featuredShelf = Shelf("featured");
        _popularShelf = Shelf("popular");
        _newShelf = Shelf("new");
        for (int i = 0; i < ListShelvesMost; i++)
            _listShelves.Add(Shelf("list" + i));
        _recentShelf = Shelf("recent");

        _browseEmpty = _browseContent.AddSlot("Empty");
        _browseEmpty.AttachComponent<RectTransform>();
        BrowserParts.Height(_browseEmpty, 40f);
        LocaleTextRegistry.Bind(_parts.Label(_browseEmpty, BrowseEmpty.Resolve(), DashTheme.FontBody, DashTheme.TextMuted,
            BrowserParts.Weight.Regular, wrap: true), BrowseEmpty);
        _browseEmpty.ActiveSelf.Value = false;

        _browsePage.ActiveSelf.Value = false;
    }

    private WorldShelf Shelf(string id)
    {
        var shelf = new WorldShelf(_parts, _browseContent, id);
        shelf.Open = OpenKey;
        shelf.Paged = () => _dataDirty = true;
        shelf.SetActive(false);
        return shelf;
    }

    private void FitBrowse()
    {
        float width = SettingsUI.Rect(_browseContent).ArrangedRect.width;
        if (width > LaidOutViewportFloor && MathF.Abs(width - _browseWidth) > 0.5f)
        {
            _browseWidth = width;
            _columns = System.Math.Max(1, (int)((width + DashTheme.GapLarge) / (WorldCard.DefaultWidth + DashTheme.GapLarge)));
            _browseSizer.Invalidate();
            _dataDirty = true;
        }
        _browseBar.Refresh();
    }

    // the published shelves are a page of the content service each, asked on open and every while after
    private void AskShelves(bool force)
    {
        if (!force && _shelvesAskedAgo < ShelfAskEvery)
            return;
        _shelvesAskedAgo = 0f;
        int ticket = ++_shelfTicket;
        StartTask(async () =>
        {
            var featured = await WorldDirectory.FeaturedAsync(1, ShelfFetch);
            var popular = await WorldDirectory.PopularAsync(1, ShelfFetch);
            var newest = await WorldDirectory.NewestAsync(1, ShelfFetch);
            await WorldContext.ToWorld();
            if (IsDestroyed || ticket != _shelfTicket)
                return;
            if (featured.Ok)
                _featured = featured.Items;
            if (popular.Ok)
                _popular = popular.Items;
            if (newest.Ok)
                _newest = newest.Items;
            _dataDirty = true;
        });
    }

    private void TickShelves(float delta)
    {
        _shelvesAskedAgo += delta;
        if (_page == Page.Browse && _shelvesAskedAgo >= ShelfAskEvery)
            AskShelves(force: false);
    }

    private void SyncBrowse()
    {
        bool structural = false;
        int columns = _columns;

        var focused = Manager?.FocusedWorld;
        var tiles = new List<OpenWorldsBand.Entry>(_openWorlds.Count);
        foreach (var world in _openWorlds)
        {
            bool current = ReferenceEquals(world, focused);
            var entry = new OpenWorldsBand.Entry
            {
                Key = KeyForWorld(world),
                Name = WorldDisplayName(world),
                Meta = OpenMeta(world, current),
                Current = current,
                Mode = world.Mode,
                Close = CloseActionFor(world),
            };
            if (current)
                tiles.Insert(0, entry);
            else
                tiles.Add(entry);
        }
        structural |= _openBand.Apply(tiles, OpenWorldsBand.ColumnsFor(_browseWidth > 0f ? _browseWidth : 880f));
        if (_openBand.Root.ActiveSelf.Value != tiles.Count > 0)
        {
            _openBand.Root.ActiveSelf.Value = tiles.Count > 0;
            structural = true;
        }

        var friendSessions = WorldDirectory.FriendSessions();
        var friendCards = new List<WorldCardData>(friendSessions.Count);
        foreach (var session in friendSessions)
        {
            var card = LiveCard(session);
            if (!session.IsOpenHere && session.HasSpace && WorldDirectory.CanJoin(session) == JoinBlock.None)
            {
                var captured = session;
                card.ActionLabel = JoinWord.Resolve();
                card.ActionColour = ActionColour.Join;
                card.Action = () => JoinSessionPressed(captured);
            }
            friendCards.Add(card);
        }
        structural |= ShowShelf(_friendsShelf, FriendsShelf.Resolve(), FriendsSub(friendCards.Count).Resolve(), friendCards, columns, null);

        var elsewhere = WorldDirectory.FriendsElsewhere();
        if (_elsewhere.Apply(elsewhere, _facesLanded))
            structural = true;
        bool showElsewhere = elsewhere.Count > 0;
        if (_elsewhere.Root.ActiveSelf.Value != showElsewhere)
        {
            _elsewhere.Root.ActiveSelf.Value = showElsewhere;
            structural = true;
        }
        if (showElsewhere)
        {
            int rows = (elsewhere.Count + columns - 1) / columns;
            float height = rows * FriendElsewhereBand.TileHeight + (rows - 1) * DashTheme.Gap;
            var element = _elsewhere.Root.GetComponent<LayoutElement>();
            if (element != null)
            {
                BrowserParts.SetFloat(element.MinHeight, height);
                BrowserParts.SetFloat(element.PreferredHeight, height);
            }
        }

        // going on now, a shelf per what it's for, busiest first
        var now = WorldDirectory.HappeningNow(ShelfFetch);
        for (int i = 0; i < _nowShelves.Count; i++)
        {
            var shelf = _nowShelves[i];
            if (i >= now.Count)
            {
                structural |= HideShelf(shelf);
                continue;
            }
            var group = now[i];
            var cards = new List<WorldCardData>(group.Sessions.Count);
            foreach (var session in group.Sessions)
                cards.Add(LiveCard(session));
            string title = group.Category.Length > 0 ? WorldBrowsingWords.Category(group.Category) : NowShelf.Resolve();
            string category = group.Category;
            structural |= ShowShelf(shelf, title, NowSub(group.People, group.Sessions.Count).Resolve(), cards, columns,
                () => SeeAllNow(category));
        }

        structural |= ShowShelf(_featuredShelf, FeaturedShelf.Resolve(), string.Empty, WorldCards(_featured), columns,
            () => SeeAllSorted(SearchSort.Popular, featured: true));
        structural |= ShowShelf(_popularShelf, PopularShelf.Resolve(), string.Empty, WorldCards(_popular), columns,
            () => SeeAllSorted(SearchSort.Popular, featured: false));
        structural |= ShowShelf(_newShelf, NewShelf.Resolve(), string.Empty, WorldCards(_newest), columns,
            () => SeeAllSorted(SearchSort.New, featured: false));

        // each list of yours, its first worlds by the last record known of them
        var lists = WorldDirectory.Lists;
        for (int i = 0; i < _listShelves.Count; i++)
        {
            var shelf = _listShelves[i];
            if (i >= lists.Count || lists[i].Count == 0)
            {
                structural |= HideShelf(shelf);
                continue;
            }
            var list = lists[i];
            var cards = new List<WorldCardData>();
            for (int j = 0; j < list.WorldIds.Count && cards.Count < ShelfFetch; j++)
            {
                var info = WorldDirectory.Cached(list.WorldIds[j]);
                if (info != null)
                    cards.Add(PublishedCard(info));
            }
            string listId = list.Id;
            structural |= ShowShelf(shelf, ListShelf(list.Name).Resolve(), CountSub(list.Count).Resolve(), cards, columns,
                () => OpenList(listId));
        }

        var recents = WorldDirectory.Recents;
        var recentCards = new List<WorldCardData>(System.Math.Min(recents.Count, ShelfFetch));
        for (int i = 0; i < recents.Count && recentCards.Count < ShelfFetch; i++)
            recentCards.Add(RecentCard(recents[i]));
        structural |= ShowShelf(_recentShelf, RecentShelf.Resolve(), string.Empty, recentCards, columns, () => SelectPlace(Place.Recent));

        bool anything = tiles.Count > 0 || friendCards.Count > 0 || showElsewhere || now.Count > 0 || _featured.Count > 0
            || _popular.Count > 0 || _newest.Count > 0 || recentCards.Count > 0;
        if (_browseEmpty.ActiveSelf.Value == anything)
        {
            _browseEmpty.ActiveSelf.Value = !anything;
            structural = true;
        }

        if (structural)
        {
            _browseSizer.Invalidate();
            _structural = true;
        }
    }

    private bool ShowShelf(WorldShelf shelf, string title, string sub, List<WorldCardData> cards, int columns, Action? seeAll)
    {
        if (cards.Count == 0)
            return HideShelf(shelf);
        bool structural = !shelf.IsActive;
        shelf.SetActive(true);
        shelf.SeeAll = seeAll;
        structural |= shelf.Apply(title, sub, cards, columns, _faces, _facesLanded, seeAll != null && cards.Count > columns);
        return structural;
    }

    private static bool HideShelf(WorldShelf shelf)
    {
        if (!shelf.IsActive)
            return false;
        shelf.SetActive(false);
        return true;
    }

    private WorldCardData LiveCard(LiveSession session)
    {
        string key = "live|" + session.SessionId;
        var world = session.Published ? WorldDirectory.Cached(session.WorldId) : null;
        var art = OfferThumbnail(key, session.ThumbnailBase64, session.ThumbnailUrl);
        if (art == null && world != null)
            art = OfferHash("pub|" + world.Id, world.ThumbnailHash);
        var meta = new List<string>(3);
        if (!string.IsNullOrEmpty(session.HostName))
            meta.Add(HostSession(session.HostName).Resolve());
        if (session.Language.Length > 0)
            meta.Add(WorldBrowsingWords.Language(session.Language));
        return new WorldCardData
        {
            Key = key,
            Name = string.IsNullOrWhiteSpace(session.Name) ? UnnamedWorld.Resolve() : session.Name,
            Meta = string.Join(" · ", meta),
            Mode = ModeOf(session.Mode),
            Badge = Fullness(session.People, session.Capacity).Resolve(),
            Highlighted = session.IsOpenHere,
            Art = art,
            GroupTag = session.GroupTag,
            Friends = session.Friends.Count > 0 ? session.Friends : null,
            Mature = session.Mature,
            People = session.People,
            Capacity = session.Capacity,
            Platform = world?.Platform ?? string.Empty,
            Labels = world?.Labels,
        };
    }

    private List<WorldCardData> WorldCards(IReadOnlyList<PublishedWorldInfo> worlds)
    {
        var cards = new List<WorldCardData>(worlds.Count);
        foreach (var world in worlds)
            cards.Add(PublishedCard(world));
        return cards;
    }

    private WorldCardData PublishedCard(PublishedWorldInfo world)
    {
        string key = "pub|" + world.Id;
        var live = WorldDirectory.LiveOf(world.Id);
        var meta = new List<string>(3);
        if (live.Any)
            meta.Add(Here(live.People).Resolve());
        if (!string.IsNullOrEmpty(world.OwnerName))
            meta.Add(By(world.OwnerName!).Resolve());
        else if (world.Visits > 0)
            meta.Add(Visits(world.Visits).Resolve());
        return new WorldCardData
        {
            Key = key,
            Name = world.Name,
            Meta = string.Join(" · ", meta),
            Mode = ModeOf(world.ModeLock ?? world.Version?.Mode),
            Badge = world.Featured ? FeaturedShelf.Resolve() : null,
            Highlighted = PublishedWorldDoor.OpenHere(world.Id) != null,
            // a world with no picture of its own borrows one of its live sessions'
            Art = string.IsNullOrEmpty(world.ThumbnailHash) && live.Sessions.Count > 0
                ? OfferThumbnail("live|" + live.Sessions[0].SessionId, live.Sessions[0].ThumbnailBase64, live.Sessions[0].ThumbnailUrl)
                : OfferHash(key, world.ThumbnailHash),
            Friends = live.Friends.Count > 0 ? live.Friends : null,
            Mature = world.Mature,
            People = live.Any ? live.People : 0,
            Capacity = live.Any ? live.Capacity : 0,
            Platform = world.Platform,
            Labels = world.Labels,
        };
    }

    private WorldCardData RecentCard(RecentVisit visit)
    {
        string key = "recent|" + visit.Key;
        var meta = new List<string>(2) { SessionRow.Ago(DateTime.UtcNow - visit.VisitedAt) };
        if (!string.IsNullOrEmpty(visit.HostName))
            meta.Add(HostSession(visit.HostName).Resolve());
        var captured = visit;
        return new WorldCardData
        {
            Key = key,
            Name = string.IsNullOrWhiteSpace(visit.Name) ? visit.World?.Name ?? UnnamedWorld.Resolve() : visit.Name,
            Meta = string.Join(" · ", meta),
            Mode = ModeOf(visit.World?.ModeLock ?? visit.World?.Version?.Mode),
            Art = OfferHash(key, visit.ThumbnailHash ?? visit.World?.ThumbnailHash),
            Mature = visit.World?.Mature == true,
            Platform = visit.World?.Platform ?? string.Empty,
            Labels = visit.World?.Labels,
            ActionLabel = RejoinWord.Resolve(),
            ActionColour = ActionColour.Join,
            Action = () => RejoinPressed(captured),
        };
    }

    private void OpenKey(string key)
    {
        if (key.StartsWith("pub|", StringComparison.Ordinal))
        {
            OpenPublishedDetail(key.Substring(4));
            return;
        }
        if (key.StartsWith("open|", StringComparison.Ordinal))
        {
            OpenOpenDetail(key);
            return;
        }
        if (key.StartsWith("group|", StringComparison.Ordinal))
        {
            OpenLiveDetail(key.Substring(6));
            return;
        }
        if (key.StartsWith("live|", StringComparison.Ordinal))
        {
            string sessionId = key.Substring(5);
            foreach (var session in WorldDirectory.Sessions(new SessionFilter { IncludeOpenHere = true }))
            {
                if (!string.Equals(session.SessionId, sessionId, StringComparison.OrdinalIgnoreCase))
                    continue;
                if (session.Published)
                    OpenPublishedDetail(session.WorldId);
                else
                    OpenLiveDetail(WorldGroup.KeyOf(session.Entry));
                return;
            }
            return;
        }
        if (key.StartsWith("recent|", StringComparison.Ordinal))
        {
            string recentKey = key.Substring(7);
            foreach (var visit in WorldDirectory.Recents)
            {
                if (visit.Key == recentKey)
                {
                    OpenVisitWorld(visit, said: null);
                    return;
                }
            }
        }
    }

    private void OpenVisitWorld(RecentVisit visit, LocaleText? said)
    {
        if (!string.IsNullOrEmpty(visit.WorldId) && visit.WorldId!.StartsWith("W-", StringComparison.Ordinal))
        {
            OpenPublishedDetail(visit.WorldId);
            if (said is { } line)
                SetStatus(line.Resolve(), DashTheme.TextDim);
            return;
        }
        if (!string.IsNullOrEmpty(visit.WorldId))
        {
            OpenLiveDetail("id:" + visit.WorldId);
            return;
        }
        SetStatus(RecentNoWorld.Resolve(), DashTheme.Warning);
    }

    private void RejoinPressed(RecentVisit visit)
    {
        StartTask(async () =>
        {
            var target = await WorldDirectory.RejoinTargetAsync(visit);
            await WorldContext.ToWorld();
            if (IsDestroyed)
                return;
            if (target != null)
                JoinSessionPressed(target);
            else
                OpenVisitWorld(visit, RecentGone);
        });
    }

    // a press on a live session joins it, waits for room or says why not
    private void JoinSessionPressed(LiveSession session)
    {
        if (session.IsOpenHere)
        {
            foreach (var world in _openWorlds)
            {
                if (string.Equals(world.SessionID?.Value, session.SessionId, StringComparison.OrdinalIgnoreCase))
                {
                    FocusWorld(world);
                    return;
                }
            }
        }
        if (JoinFlow.IsWaitingFor(session.SessionId))
        {
            JoinFlow.Cancel();
            return;
        }
        var block = WorldDirectory.CanJoin(session);
        if (block == JoinBlock.Full || !session.HasSpace)
        {
            JoinFlow.WaitForSpace(session.Entry);
            _dataDirty = true;
            return;
        }
        if (block != JoinBlock.None)
        {
            SetStatus(WorldBrowsingWords.Block(block), DashTheme.Warning);
            return;
        }
        JoinEntry(session.Entry);
    }

    private void SeeAllNow(string category)
    {
        ResetSearch();
        _searchSort = SearchSort.People;
        _searchCategory = category;
        SelectPlace(Place.Search);
    }

    private void SeeAllSorted(SearchSort sort, bool featured)
    {
        ResetSearch();
        _searchSort = sort;
        if (featured)
            _searchShow.Add(SearchShow.Featured);
        SelectPlace(Place.Search);
    }

    private void OpenList(string listId)
    {
        _savedList = listId;
        SelectPlace(Place.Saved);
    }
}
