// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Helio.UI;
using Helio.UI.Listing;
using Lumora.Core.Components.UI.Worlds;
using Lumora.Core.Localization;
using Lumora.Core.Math;

namespace Lumora.Core.Components.UI;

[ComponentCategory("Hidden")]
[UserspaceOnly]
public sealed partial class BigWorldsPage : QuickPage
{
    private const float PadTop = 16f;
    private const float Side = 20f;
    private const float Gap = 12f;

    private enum View
    {
        List,
        World,
        Start,
    }

    private static readonly (QuickWorldFeed.List List, string Icon, LocaleText Word, LocaleText Line)[] Rows =
    {
        (QuickWorldFeed.List.Open, "live", QuickWorldLocale.ListOpen, QuickWorldLocale.ListOpenLine),
        (QuickWorldFeed.List.Popular, "star", QuickWorldLocale.ListPopular, QuickWorldLocale.ListPopularLine),
        (QuickWorldFeed.List.New, "new-world", QuickWorldLocale.ListNew, QuickWorldLocale.ListNewLine),
        (QuickWorldFeed.List.Saved, "save", QuickWorldLocale.ListSaved, QuickWorldLocale.ListSavedLine),
        (QuickWorldFeed.List.Been, "undo", QuickWorldLocale.ListBeen, QuickWorldLocale.ListBeenLine),
        (QuickWorldFeed.List.Mine, "home", QuickWorldLocale.ListMine, QuickWorldLocale.ListMineLine),
    };

    // scroll place per list, the two extra are the search results and the worlds open here
    private readonly float[] _places = new float[Rows.Length + 2];
    private BigSideList? _side;
    private Slot? _listView;
    private BigTitleRow? _head;
    private Slot? _gridHost;
    private QuickWorldGrid? _grid;
    private QuickWorldPage? _world;
    private QuickStartPage? _start;
    private View _view = View.List;
    private QuickWorldFeed.List _list = QuickWorldFeed.List.Open;
    private bool _searching;
    private int _drawn = -1;
    private float2 _laidFor;

    public override LocaleText Title => QuickWorldLocale.Title;

    internal QuickWorldFeed? Feed => Frame?.WorldFeed;
    internal BigSideList? SideList => _side;
    internal BigTitleRow? Head => _head;
    internal QuickWorldGrid? Grid => _grid;
    internal QuickWorldPage? WorldPage => _world;
    internal QuickStartPage? StartPage => _start;
    internal QuickWorldFeed.List Current => _searching ? QuickWorldFeed.List.Found : _list;
    internal QuickWorldFeed.List Picked => _list;
    public bool ShowsWorld => _view == View.World;
    public bool ShowsStart => _view == View.Start;

    protected override void Build(Slot root, Dashboard dash)
    {
        var hue = ActionColour.Of(ActionColour.Worlds);
        _side = new BigSideList(dash, root, hue, id => PickList((QuickWorldFeed.List)id));
        foreach (var (list, icon, word, _) in AllRows)
            _side.Add((int)list, icon, word);
        _side.Select((int)_list);
        if (Rich)
            _side.AddButton("plus", WorldsLocale.CreateTitle, ActionColour.Of(ActionColour.NewWorld), () => Worlds?.OpenNewWorld(), loud: true);
        else
            _side.AddButton("plus", QuickWorldLocale.StartTitle, ActionColour.Of(ActionColour.NewWorld), OpenStart);

        _listView = SettingsUI.Fill(_side.Content, "List");
        var head = SettingsUI.Child(_listView, "Head", new float2(0f, 1f), new float2(1f, 1f), new float2(Side, -(PadTop + 40f)), new float2(-Side, -PadTop));
        _head = new BigTitleRow(dash, head, () => { }, Rich ? RichSearch : QuickWorldLocale.Search, Typed, () => Feed?.SearchNow());
        if (Rich)
            BuildRich(dash);
        _gridHost = SettingsUI.Fill(_listView, "Grid", Side, 0f, Side, PadTop + 40f + Gap);
        _grid = new QuickWorldGrid(dash, _gridHost, Feed!, Line, OpenWorld, () => Feed?.Further(Current), Rich ? ActOf : null);

        _world = Page<QuickWorldPage>("World");
        _world.GoBack = ShowList;
        _world.SearchFor = SearchFor;
        // a window starts worlds from its own sheet instead
        if (Rich)
            return;
        _start = Page<QuickStartPage>("Start");
        _start.GoBack = ShowList;
    }

    private T Page<T>(string name) where T : QuickPage, new()
    {
        var slot = SettingsUI.Fill(_side!.Content, name);
        var page = slot.AttachComponent<T>();
        if (Menu != null)
            page.Bind(Menu);
        else
            page.Bind(Frame!);
        slot.ActiveSelf.Value = false;
        return page;
    }

    private string Line(QuickWorldEntry entry)
        => Rich ? RichLine(entry) : Current == QuickWorldFeed.List.Mine ? QuickWorldWords.MineLine(entry) : QuickWorldWords.CreatorLine(entry);

    internal void PickList(QuickWorldFeed.List list)
    {
        bool same = list == _list && !_searching && _view == View.List;
        KeepPlace();
        LeaveSheet();
        DropFilters();
        _searching = false;
        _head!.Clear();
        _list = list;
        // pressing the open row again asks for whats new, that and a stale list both start from the top
        if (Feed?.Show(list) == true || same)
            _places[(int)list] = 0f;
        if (same)
            Feed?.Again(list);
        Enter(View.List);
    }

    // call after one of your own worlds is published, changed or taken down, the list already read is stale then
    internal void ShowMineAnew()
    {
        bool there = Current == QuickWorldFeed.List.Mine && _view == View.List;
        PickList(QuickWorldFeed.List.Mine);
        if (!there)
            Feed?.Again(QuickWorldFeed.List.Mine);
    }

    internal void OpenWorld(QuickWorldEntry entry)
    {
        if (_world == null)
            return;
        KeepPlace();
        LeaveSheet();
        _world.Open(entry);
        Enter(View.World);
    }

    private string StartWord => (Rich ? WorldsLocale.CreateTitle : QuickWorldLocale.StartTitle).Resolve();

    internal void OpenStart()
    {
        if (Rich)
        {
            Worlds?.OpenNewWorld();
            return;
        }
        KeepPlace();
        Enter(View.Start);
    }

    private void ShowList() => Enter(View.List);

    private void SearchFor(string words)
    {
        if (_head?.Search is not { } box)
            return;
        Enter(View.List);
        box.Text.Value = words;
        Feed?.SearchNow();
    }

    private void Enter(View view)
    {
        _view = view;
        ListingStyle.SetActive(_listView!, view == View.List);
        if (view != View.World)
            _world!.Hide();
        if (view != View.Start)
            _start?.Hide();
        _side!.Select(view == View.Start || _searching ? -1 : (int)_list);
        if (view == View.World)
            _world!.Show();
        else if (view == View.Start)
            _start!.Show();
        else
        {
            _drawn = -1;
            _grid!.Place = _places[PlaceAt];
            Poll();
        }
        Slot.GetComponentInParents<Canvas>()?.MarkLayoutDirty();
    }

    private int PlaceAt => _searching ? Rows.Length : (int)_list;

    private void KeepPlace()
    {
        if (_view == View.List && _grid != null)
            _places[PlaceAt] = _grid.Place;
    }

    private void Typed(string text)
    {
        var feed = Feed;
        if (feed == null || _grid == null)
            return;
        string before = feed.SearchText;
        feed.Type(text);
        if (before == feed.SearchText)
            return;
        Found(feed);
    }

    private void Found(QuickWorldFeed feed)
    {
        bool searching = feed.Finding;
        if (searching != _searching)
        {
            KeepPlace();
            _searching = searching;
        }
        if (searching)
            _places[PlaceAt] = 0f;
        _grid!.Place = _places[PlaceAt];
        _side!.Select(searching ? -1 : (int)_list);
        _drawn = -1;
        Poll();
    }

    protected override void OnShown()
    {
        Feed?.Wake();
        if (!_searching && Feed?.Show(_list) == true)
        {
            _places[(int)_list] = 0f;
            if (_view == View.List)
                _grid!.Place = 0f;
        }
        _drawn = -1;
        if (SheetUp)
            return;
        if (_view == View.World)
            _world?.Show();
        else if (_view == View.Start)
            _start?.Show();
    }

    protected override void OnHidden()
    {
        KeepPlace();
        _world?.Hide();
        _start?.Hide();
    }

    protected internal override bool Back()
    {
        if (SheetUp)
            return Worlds!.CloseSheet();
        if (_view == View.World)
            return _world!.Back();
        if (_view == View.Start)
            return _start!.Back();
        if (!_searching)
            return false;
        DropFilters();
        _head!.Clear();
        return true;
    }

    internal override void Reselected()
    {
        if (_view != View.List || _searching)
            PickList(_list);
        else
            _grid!.Place = 0f;
        _drawn = -1;
        Poll();
    }

    public override void OnCommonUpdate()
    {
        base.OnCommonUpdate();
        // a rect that was never laid out reports 100 by 100 for some reason, dont lay the page out with that - xlinka
        if (Built && RectTransform?.ArrangedRect is { width: > 101f } rect && (rect.width != _laidFor.x || rect.height != _laidFor.y))
        {
            _laidFor = new float2(rect.width, rect.height);
            Lay();
        }
    }

    private void Lay()
    {
        if (_laidFor.x <= 1f)
            return;
        _side!.Layout(_laidFor.x, _laidFor.y);
        var offsets = SettingsUI.Rect(_side.Content);
        float width = _laidFor.x - offsets.OffsetMin.Value.x - Side * 2f;
        float height = _laidFor.y + offsets.OffsetMax.Value.y;
        _head!.Layout(width);
        float top = PadTop + _head.Height + Gap;
        SettingsUI.SetOffsets(SettingsUI.Rect(_head.Slot), new float2(Side, -(PadTop + _head.Height)), new float2(-Side, -PadTop));
        if (Rich)
        {
            height -= LayFoot();
            top = LayRich(width, height, top);
        }
        SettingsUI.SetOffsets(SettingsUI.Rect(_gridHost!), new float2(Side, 0f), new float2(-Side, -top));
        _grid!.Layout(width, MathF.Max(40f, height - top));
        Slot.GetComponentInParents<Canvas>()?.MarkLayoutDirty();
    }

    protected override void Poll()
    {
        var feed = Feed;
        if (feed == null || _grid == null)
            return;
        if (Rich)
            PollRich(feed);
        int version = feed.Version;
        if (version != _drawn)
        {
            _drawn = version;
            foreach (var (list, _, _, _) in AllRows)
                _side!.SetCount((int)list, feed.CountOf(list));
            if (_view == View.List)
                Draw(feed);
        }
        if (_view == View.List)
            _grid.Refresh();
    }

    private void Draw(QuickWorldFeed feed)
    {
        var list = Current;
        float before = _head!.Height;
        if (Rich)
            DrawRich(feed, list);
        else if (_searching)
            _head.Set(QuickWorldLocale.Results(feed.SearchText).Resolve(),
                (feed.Reachable ? QuickWorldLocale.ResultsLine : QuickWorldLocale.ResultsLineLocal).Resolve(), back: false);
        else
        {
            var row = Rows[(int)list];
            bool local = list == QuickWorldFeed.List.Open && !feed.Reachable && feed.Entries(list).Count > 0;
            _head.Set(row.Word.Resolve(), (local ? QuickWorldLocale.ListOpenLocal : row.Line).Resolve(), back: false);
        }
        if (_head.Height != before)
            Lay();
        _grid!.Set(feed.Entries(list), feed.HasMore(list));
        Say(feed, list);
    }

    private void Say(QuickWorldFeed feed, QuickWorldFeed.List list)
    {
        switch (feed.StateOf(list))
        {
            case QuickWorldFeed.State.Ready:
                _grid!.Say(null);
                break;
            case QuickWorldFeed.State.Loading:
                _grid!.Say((_searching ? QuickWorldLocale.Searching : QuickWorldLocale.Loading).Resolve(), _searching ? "inspect" : "worlds");
                break;
            case QuickWorldFeed.State.Offline:
                _grid!.Say(QuickWorldLocale.Offline.Resolve(), "alert", QuickWorldLocale.Again.Resolve(), Again);
                break;
            case QuickWorldFeed.State.SignedOut:
                _grid!.Say((list switch
                {
                    QuickWorldFeed.List.Saved => QuickWorldLocale.SavedSignedOut,
                    QuickWorldFeed.List.Been => QuickWorldLocale.BeenSignedOut,
                    _ => QuickWorldLocale.MineSignedOut,
                }).Resolve(), IconOf(list), QuickLocale.SignIn.Resolve(), SignIn);
                break;
            default:
                SayEmpty(feed, list);
                break;
        }
    }

    private void SayEmpty(QuickWorldFeed feed, QuickWorldFeed.List list)
    {
        string icon = IconOf(list);
        switch (list)
        {
            case QuickWorldFeed.List.Found when feed.Filter is { Any: true }:
                _grid!.Say(NothingMatches.Resolve(), "inspect", WorldFilterPanel.ClearAll.Resolve(), ClearFilters);
                break;
            case QuickWorldFeed.List.Found:
                _grid!.Say(QuickWorldLocale.NoResults(feed.SearchText).Resolve(), "inspect");
                break;
            case QuickWorldFeed.List.Open:
                _grid!.Say(QuickWorldLocale.OpenEmpty.Resolve(), icon, StartWord, OpenStart);
                break;
            case QuickWorldFeed.List.Mine:
                _grid!.Say(QuickWorldLocale.MineEmpty.Resolve(), icon, StartWord, OpenStart);
                break;
            case QuickWorldFeed.List.Saved:
                _grid!.Say(QuickWorldLocale.SavedEmpty.Resolve(), icon);
                break;
            case QuickWorldFeed.List.Been:
                _grid!.Say(QuickWorldLocale.BeenEmpty.Resolve(), icon);
                break;
            case QuickWorldFeed.List.Here:
                _grid!.Say(OpenNone.Resolve(), icon, StartWord, OpenStart);
                break;
            default:
                _grid!.Say(QuickWorldLocale.PublishedEmpty.Resolve(), icon);
                break;
        }
    }

    private static string IconOf(QuickWorldFeed.List list)
        => list == QuickWorldFeed.List.Open || (int)list >= Rows.Length ? "worlds" : Rows[(int)list].Icon;

    private void Again()
    {
        Feed?.Again(Current);
        _drawn = -1;
        Poll();
    }

    private void SignIn()
    {
        if (Dash?.DeskScreen is HomeScreen home)
            home.OpenSignIn();
        else
            Dash?.TopBar?.Account?.OpenSignInDialog();
    }
}
