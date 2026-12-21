// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Helio.UI;
using Helio.UI.Listing;
using Lumora.Core.Components.UI.Worlds;
using Lumora.Core.Localization;
using Lumora.Core.Management;
using Lumora.Core.Math;
using Lumora.Core.WorldBrowsing;

namespace Lumora.Core.Components.UI;

public sealed partial class BigWorldsPage
{
    private const float BarGap = 10f;

    private static readonly LocaleText RichSearch = "Worlds.Query.Search".AsLocale("Search worlds, creators and tags");
    private static readonly LocaleText RecentWord = "Worlds.Place.Recent".AsLocale("Recent");
    private static readonly LocaleText MineWord = "Worlds.Filter.Mine".AsLocale("My Worlds");
    private static readonly LocaleText HereWord = "Worlds.Place.Open".AsLocale("Open here");
    private static readonly LocaleText HereLine = "Worlds.Place.Open.Line".AsLocale("Worlds that are open on this device right now");
    private static readonly LocaleText OpenNone = "Worlds.Empty.Open".AsLocale("No worlds open. Host one with + New World.");
    private static readonly LocaleText NothingMatches = "Worlds.Search.Nothing".AsLocale("Nothing matches. Try fewer filters or other words.");
    private static readonly LocaleText Unreachable = "Worlds.Search.Unreachable".AsLocale("The world list can't be reached right now, only sessions found here are shown.");
    private static readonly LocaleText SavedGone = "Worlds.Saved.Gone".AsLocale("{0, plural, one {# world in this list was taken down or made private.} other {# worlds in this list were taken down or made private.}}");
    private static readonly LocaleText Matching = "Worlds.Filters.Title".AsLocale("Worlds that match");
    private static readonly LocaleText RefreshLabel = "Worlds.Refresh".AsLocale("Refresh");
    private static readonly LocaleText ClearPastLabel = "Worlds.Recent.Clear".AsLocale("Clear history");
    private static readonly LocaleText Rejoin = "Worlds.Card.Rejoin".AsLocale("Rejoin");
    private static readonly LocaleText CloseWord = "Worlds.Close.Button".AsLocale("Close");
    private static readonly LocaleText Hosting = "Worlds.Here.Hosting".AsLocale("Hosting");
    private static readonly LocaleText Guest = "Worlds.Here.Guest".AsLocale("Guest");
    private static readonly LocaleText HereHosting = "Worlds.Here.NowHosting".AsLocale("You are here, hosting");
    private static readonly LocaleText HereGuest = "Worlds.Here.NowGuest".AsLocale("You are here as a guest");
    private static LocaleText AgoWith(string ago, string host) => "Worlds.Line.AgoWith".AsLocale("{0}, hosted by {1}", ago, host);
    private static LocaleText Pair(string first, string second) => "Worlds.Line.Pair".AsLocale("{0}, {1}", first, second);

    private OpenWorldsStrip? _strip;
    private Slot? _stripHost;
    private WorldFilterPanel? _panel;
    private Slot? _panelHost;
    private WorldListsBar? _lists;
    private Slot? _listsHost;
    private Slot? _pastHost;
    private BigTool? _past;
    private BigTool? _filters;
    private SocialJoinStrip? _joins;
    private bool _filtering;
    private float _foot;
    private long _hereSeen;

    private WorldsScreen? Worlds => Frame as WorldsScreen;
    private bool SheetUp => Worlds?.SheetUp == true;

    internal OpenWorldsStrip? Strip => _strip;
    internal WorldFilterPanel? FilterPanel => _filtering ? _panel : null;
    internal WorldListsBar? ListsBar => _lists;
    internal BigTool? PastTool => _past;
    internal BigTool? FiltersTool => _filters;
    internal SocialJoinStrip? Joins => _joins;
    internal Slot? Room => _side?.Content;
    internal float Foot => _foot;

    private static (QuickWorldFeed.List List, string Icon, LocaleText Word, LocaleText Line)[]? _richRows;

    private static (QuickWorldFeed.List List, string Icon, LocaleText Word, LocaleText Line)[] RichRows => _richRows ??= new[]
    {
        Rows[0], Rows[1], Rows[2], Rows[3],
        (QuickWorldFeed.List.Been, "undo", RecentWord, QuickWorldLocale.ListBeenLine),
        (QuickWorldFeed.List.Mine, "home", MineWord, QuickWorldLocale.ListMineLine),
        (QuickWorldFeed.List.Here, "session", HereWord, HereLine),
    };

    private (QuickWorldFeed.List List, string Icon, LocaleText Word, LocaleText Line)[] AllRows => Rich ? RichRows : Rows;

    private (QuickWorldFeed.List List, string Icon, LocaleText Word, LocaleText Line) RowOf(QuickWorldFeed.List list)
        => Array.Find(AllRows, r => r.List == list);

    private void BuildRich(Dashboard dash)
    {
        var hue = ActionColour.Of(ActionColour.Worlds);
        _head!.AddTool("refresh", RefreshLabel, hue, RefreshAll);
        _filters = _head.AddTool("filter", WorldFilterPanel.Open, hue, () => SetFiltering(!_filtering));
        _stripHost = SettingsUI.Child(_listView!, "YoureIn", new float2(0f, 1f), new float2(1f, 1f), float2.Zero, float2.Zero);
        _strip = new OpenWorldsStrip(dash, _stripHost, world => Worlds?.OpenHere(world), world => Worlds?.CloseWorld(world),
            world => Worlds?.CanClose(world) == true, () => PickList(QuickWorldFeed.List.Here));
        _panelHost = SettingsUI.Child(_listView!, "Filters", new float2(0f, 1f), new float2(1f, 1f), float2.Zero, float2.Zero);
        _panel = new WorldFilterPanel(dash, _panelHost, Feed!.Filter!, FilterChanged);
        _panelHost.ActiveSelf.Value = false;
        _listsHost = SettingsUI.Child(_listView!, "Lists", new float2(0f, 1f), new float2(1f, 1f), float2.Zero, float2.Zero);
        _lists = new WorldListsBar(dash, _listsHost, PickSaved, () => Worlds?.RenameList(Feed?.SavedPick), () => Worlds?.DeleteList(Feed?.SavedPick));
        _listsHost.ActiveSelf.Value = false;
        _pastHost = SettingsUI.Child(_listView!, "Past", new float2(0f, 1f), new float2(1f, 1f), float2.Zero, float2.Zero);
        _past = new BigTool(dash, _pastHost, "trash", ClearPastLabel, DashTheme.Negative, () => Worlds?.ClearHistory());
        _pastHost.ActiveSelf.Value = false;
        _joins = new SocialJoinStrip(dash, SettingsUI.Child(_side!.Content, "Joining", float2.Zero, new float2(1f, 0f),
            new float2(Side, Gap), new float2(-Side, Gap + SocialJoinStrip.Height)), () => Worlds?.StartOwnAfterFailure());
    }

    internal void SetFiltering(bool on)
    {
        if (_filtering == on || _panel == null)
            return;
        _filtering = on;
        ListingStyle.SetActive(_panelHost!, on);
        PaintFilters();
        Lay();
    }

    private void FilterChanged()
    {
        if (Feed is not { } feed)
            return;
        feed.Refilter();
        PaintFilters();
        Found(feed);
    }

    private void PaintFilters()
    {
        int count = Feed?.Filter?.Count ?? 0;
        _filters!.Set(count > 0 ? WorldFilterPanel.OpenWith(count) : WorldFilterPanel.Open);
        _filters.Light(_filtering || count > 0);
        _panel!.Paint();
        _head!.Relay();
    }

    private void DropFilters()
    {
        if (!Rich || _panel == null || Feed?.Filter is not { Any: true } filter)
            return;
        filter.Clear();
        Feed.Refilter();
        PaintFilters();
    }

    private void ClearFilters()
    {
        DropFilters();
        Found(Feed!);
    }

    internal void ShowFiltered(Action<WorldFilter> set)
    {
        if (Feed?.Filter is not { } filter)
            return;
        LeaveSheet();
        _head!.Clear();
        filter.Clear();
        set(filter);
        Enter(View.List);
        FilterChanged();
    }

    private void PickSaved(string? list)
    {
        if (Feed is not { } feed)
            return;
        _places[(int)QuickWorldFeed.List.Saved] = 0f;
        _grid!.Place = 0f;
        feed.SavedPick = list;
        _drawn = -1;
        Poll();
    }

    private void RefreshAll()
    {
        WorldDirectory.Refresh();
        Feed?.Again(Current);
        _places[PlaceAt] = 0f;
        _grid!.Place = 0f;
        _drawn = -1;
        Poll();
    }

    private void LeaveSheet()
    {
        if (Rich)
            Worlds?.CloseSheet();
    }

    internal void CoverWith(bool sheet)
    {
        if (_listView == null)
            return;
        KeepPlace();
        ListingStyle.SetActive(_listView, !sheet && _view == View.List);
        if (sheet)
            _world!.Hide();
        else
            Enter(_view);
        _side!.Select(sheet || _view == View.List && _searching ? -1 : (int)_list);
    }

    private string RichLine(QuickWorldEntry entry)
    {
        switch (Current)
        {
            case QuickWorldFeed.List.Mine:
                return QuickWorldWords.MineLine(entry);
            case QuickWorldFeed.List.Been when entry.Recent is { } visit:
                string ago = WorldAgo.Since(visit.VisitedAt);
                if (entry.Creator.Length == 0)
                    return visit.HostName is { Length: > 0 } host ? AgoWith(ago, host).Resolve() : ago;
                string who = QuickWorldWords.CreatorLine(entry);
                return who.Length > 0 ? Pair(ago, who).Resolve() : ago;
            case QuickWorldFeed.List.Here when entry.Open is { IsDestroyed: false } world:
                if (world.State != World.WorldState.Running || world.IsLoading)
                    return world.LoadStateDescription.Resolve();
                bool focused = ReferenceEquals(world, Engine.Current?.WorldManager?.FocusedWorld);
                return (world.IsAuthority ? focused ? HereHosting : Hosting : focused ? HereGuest : Guest).Resolve();
            case QuickWorldFeed.List.Open or QuickWorldFeed.List.Found when HereOf(entry) is { } here:
                bool front = QuickWorldJoin.InFront(here);
                return (here.IsMine ? front ? HereHosting : Hosting : front ? HereGuest : Guest).Resolve();
            default:
                return entry.IsSave ? QuickWorldWords.MineLine(entry) : QuickWorldWords.CreatorLine(entry);
        }
    }

    // a live card with a session you're in says so and lights up like its Open here card, the one in front first - xlinka
    private static LiveSession? HereOf(QuickWorldEntry entry)
    {
        LiveSession? here = null;
        foreach (var session in entry.Sessions)
        {
            if (!session.IsOpenHere)
                continue;
            if (QuickWorldJoin.InFront(session))
                return session;
            here ??= session;
        }
        return here;
    }

    private static string? FrontKey(IReadOnlyList<QuickWorldEntry> entries)
    {
        foreach (var entry in entries)
        {
            if (HereOf(entry) is { } here && QuickWorldJoin.InFront(here))
                return entry.Key;
        }
        return null;
    }

    private WorldCardAct? ActOf(QuickWorldEntry entry)
    {
        if (Current == QuickWorldFeed.List.Been && entry.Recent is { } visit)
            return new WorldCardAct(Rejoin.Resolve(), "forward", ActionColour.Of(ActionColour.Join), () => Worlds?.Rejoin(visit));
        if (Current == QuickWorldFeed.List.Here && entry.Open is { IsDestroyed: false } world && Worlds?.CanClose(world) == true)
            return new WorldCardAct(CloseWord.Resolve(), "close", ActionColour.Destroy, () => Worlds?.CloseWorld(world), Danger: true);
        return null;
    }

    private void DrawRich(QuickWorldFeed feed, QuickWorldFeed.List list)
    {
        if (_searching)
        {
            var filter = feed.Filter!;
            string title = (feed.SearchText.Length > 0 ? QuickWorldLocale.Results(feed.SearchText) : Matching).Resolve();
            string line = !feed.Reachable ? Unreachable.Resolve() : filter.Any ? WorldFilterPanel.Describe(filter) : QuickWorldLocale.ResultsLine.Resolve();
            _head!.Set(title, line, back: false);
        }
        else
        {
            var row = RowOf(list);
            string line = list == QuickWorldFeed.List.Open && !feed.Reachable && feed.Entries(list).Count > 0 ? QuickWorldLocale.ListOpenLocal.Resolve()
                : list == QuickWorldFeed.List.Saved && feed.SavedGone > 0 ? SavedGone.WithArgs(feed.SavedGone).Resolve() : row.Line.Resolve();
            _head!.Set(row.Word.Resolve(), line, back: false);
        }
        _panel!.Natural = list switch
        {
            QuickWorldFeed.List.Open or QuickWorldFeed.List.Found => SearchSort.People,
            QuickWorldFeed.List.Popular => SearchSort.Popular,
            QuickWorldFeed.List.New => SearchSort.New,
            _ => null,
        };
        _panel.Paint();
        var lists = WorldDirectory.Lists;
        if (feed.SavedPick != null && !Holds(lists, feed.SavedPick))
            feed.SavedPick = null;
        bool moved = _lists!.Set(lists, feed.SavedPick);
        moved |= Show(_listsHost!, list == QuickWorldFeed.List.Saved && lists.Count > 0);
        moved |= Show(_pastHost!, list == QuickWorldFeed.List.Been && WorldDirectory.Recents.Count > 0);
        moved |= Show(_stripHost!, list != QuickWorldFeed.List.Here && feed.Entries(QuickWorldFeed.List.Here).Count > 0);
        _grid!.PickedKey = list == QuickWorldFeed.List.Here ? Engine.Current?.WorldManager?.FocusedWorld is { } focused ? Worlds?.KeyOf(focused) : null
            : list is QuickWorldFeed.List.Open or QuickWorldFeed.List.Found ? FrontKey(feed.Entries(list)) : null;
        if (moved)
            Lay();
    }

    private static bool Holds(IReadOnlyList<SavedWorldList> lists, string id)
    {
        foreach (var list in lists)
        {
            if (list.Id == id)
                return true;
        }
        return false;
    }

    private static bool Show(Slot slot, bool shown)
    {
        if (slot.ActiveSelf.Value == shown)
            return false;
        slot.ActiveSelf.Value = shown;
        return true;
    }

    // polled because nothing announces who comes and goes in the open worlds
    private void PollRich(QuickWorldFeed feed)
    {
        // the worlds own page already shows how its join is going, the strip would say it twice
        bool speaks = _view == View.World && !SheetUp && _world!.Speaks;
        if (_joins!.Step(hide: speaks))
            Lay();
        var worlds = Worlds?.OpenWorlds;
        if (worlds == null)
            return;
        long seen = 17;
        var focused = Engine.Current?.WorldManager?.FocusedWorld;
        foreach (var world in worlds)
        {
            seen = seen * 31 + world.GetHashCode();
            seen = seen * 31 + QuickMenu.PeopleIn(world) * 8L + (int)world.State * 2 + (world.IsLoading ? 1 : 0);
            seen = seen * 31 + WorldManager.DisplayName(world).GetHashCode();
        }
        seen = seen * 31 + (focused?.GetHashCode() ?? 0) + LocaleManager.CurrentLocale.GetHashCode();
        if (seen == _hereSeen)
            return;
        _hereSeen = seen;
        feed.Touch();
        _strip!.Set(worlds, focused);
    }

    // returns where the cards start, measured from the top
    private float LayRich(float width, float height, float top)
    {
        void Put(Slot host, float tall)
            => SettingsUI.SetOffsets(SettingsUI.Rect(host), new float2(Side, -(top + tall)), new float2(-Side, -top));
        if (_stripHost!.ActiveSelf.Value)
        {
            Put(_stripHost, OpenWorldsStrip.Height);
            _strip!.Layout(width);
            _hereSeen = 0;
            top += OpenWorldsStrip.Height + BarGap;
        }
        if (_listsHost!.ActiveSelf.Value)
        {
            float tall = _lists!.Layout(width);
            Put(_listsHost, tall);
            top += tall + BarGap;
        }
        if (_pastHost!.ActiveSelf.Value)
        {
            Put(_pastHost, BigTool.Height);
            SettingsUI.Place(_past!.Slot, 0f, 0f, _past.WidthFor(false), BigTool.Height);
            top += BigTool.Height + BarGap;
        }
        if (_filtering)
        {
            float tall = _panel!.Layout(width, MathF.Max(80f, (height - top) * 0.62f));
            Put(_panelHost!, tall);
            top += tall + BarGap;
        }
        return top + 2f;
    }

    private float LayFoot()
    {
        _foot = _joins is { Shown: true } ? SocialJoinStrip.Height + Gap * 2f : 0f;
        foreach (var slot in new[] { _listView!, _world!.Slot })
            SettingsUI.SetOffsets(SettingsUI.Rect(slot), new float2(0f, _foot), float2.Zero);
        Worlds?.LaySheet();
        return _foot;
    }
}
