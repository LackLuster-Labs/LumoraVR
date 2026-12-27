// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Helio.UI;
using Helio.UI.Listing;
using Lumora.Core.Localization;
using Lumora.Core.Math;
using Lumora.Nexus.Cloud.Cdn;

namespace Lumora.Core.Components.UI;

public sealed partial class MarketScreen
{
    private const float ShelfHead = 22f;
    private const float ShelfLine = 17f;
    private const float ShelfGap = 26f;
    private const float SeeAllWidth = 96f;

    private sealed class Shelf
    {
        public LocaleText Word;
        public LocaleText Line;
        public string Sort = MarketSorts.New;
        public bool Featured;
        public Slot Slot = null!;
        public Text Head = null!;
        public Text Under = null!;
        public BigAction SeeAll = null!;
        public MarketGrid Grid = null!;
        public MarketFeed.Listing? Listing;
    }

    private Slot? _browseView;
    private BigTitleRow? _head;
    private BigTool? _coins;
    private BigPane? _shelfPane;
    private Slot? _shelvesHost;
    private readonly List<Shelf> _shelves = new();
    private Slot? _listHost;
    private MarketGrid? _listGrid;
    private BigAction? _more;
    private BigEmpty? _note;
    private MarketFeed.Listing? _list;
    private Shelf? _listFrom;
    private string _searchText = string.Empty;
    private float _browseWidth;

    private bool Searching => _searchText.Length > 0;

    private void BuildBrowse(Dashboard dash, Slot content)
    {
        _browseView = SettingsUI.Fill(content, "Browse");
        var head = SettingsUI.Child(_browseView, "Head", new float2(0f, 1f), new float2(1f, 1f), new float2(Side, -(PadTop + 40f)), new float2(-Side, -PadTop));
        _head = new BigTitleRow(dash, head, () => Back(), MarketLocale.SearchAt, Typed, SearchNow);
        _coins = _head.AddTool("coin", LocaleText.Plain("0"), MarketLook.Coin, OpenCoins, MarketLook.Coin);

        _shelfPane = new BigPane(SettingsUI.Fill(_browseView, "Body", Side, 0f, Side, PadTop + 40f + Gap), DashWindow.GripSize);
        _shelvesHost = SettingsUI.Child(_shelfPane.Content, "Shelves", new float2(0f, 1f), new float2(1f, 1f), float2.Zero, float2.Zero);
        AddShelf(dash, MarketLocale.Featured, MarketLocale.FeaturedLine, MarketSorts.Popular, featured: true);
        AddShelf(dash, MarketLocale.New, MarketLocale.NewLine, MarketSorts.New, featured: false);
        AddShelf(dash, MarketLocale.Popular, MarketLocale.PopularLine, MarketSorts.Popular, featured: false);

        _listHost = SettingsUI.Child(_shelfPane.Content, "List", new float2(0f, 1f), new float2(1f, 1f), float2.Zero, float2.Zero);
        _listGrid = new MarketGrid(dash, SettingsUI.Child(_listHost, "Grid", new float2(0f, 1f), new float2(1f, 1f), float2.Zero, float2.Zero), OpenItem);
        _more = new BigAction(dash, SettingsUI.Child(_listHost, "More", new float2(0.5f, 1f), new float2(0.5f, 1f), float2.Zero, float2.Zero),
            "chevron-down", MarketLocale.ShowMore, MarketLook.Hue, BigAction.Look.Plain, () =>
            {
                if (_storesFound != null && StoresShown)
                    Feed.Further(_storesFound);
                else if (_list != null)
                    Feed.Further(_list);
            }, centred: true);
        _listHost.ActiveSelf.Value = false;
        BuildStores(dash);

        _note = new BigEmpty(dash, SettingsUI.Fill(_browseView, "Note", Side, 0f, Side, PadTop + 40f + Gap), MarketLook.Hue);
    }

    private void AddShelf(Dashboard dash, in LocaleText word, in LocaleText line, string sort, bool featured)
    {
        var shelf = new Shelf { Word = word, Line = line, Sort = sort, Featured = featured };
        shelf.Slot = SettingsUI.Child(_shelvesHost!, word.Resolve(), new float2(0f, 1f), new float2(1f, 1f), float2.Zero, float2.Zero);
        shelf.Head = SettingsUI.Label(shelf.Slot, "Head", BoldFont, 16f, DashTheme.Text, TextHorizontalAlignment.Left,
            new float2(0f, 1f), new float2(1f, 1f), new float2(0f, -ShelfHead), new float2(-(SeeAllWidth + 8f), 0f)).Shrinks();
        shelf.Head.HitTarget.Value = false;
        LocaleTextRegistry.Bind(shelf.Head, word);
        shelf.Under = SettingsUI.Label(shelf.Slot, "Line", BodyFont, 12.5f, DashTheme.TextDim, TextHorizontalAlignment.Left,
            new float2(0f, 1f), new float2(1f, 1f), new float2(0f, -(ShelfHead + ShelfLine)), new float2(-(SeeAllWidth + 8f), -ShelfHead)).Shrinks();
        shelf.Under.HitTarget.Value = false;
        LocaleTextRegistry.Bind(shelf.Under, line);
        var seeAll = SettingsUI.Child(shelf.Slot, "SeeAll", new float2(1f, 1f), new float2(1f, 1f), new float2(-SeeAllWidth, -32f), new float2(0f, -2f));
        shelf.SeeAll = new BigAction(dash, seeAll, "chevron-right", MarketLocale.SeeAll, MarketLook.Hue, BigAction.Look.Plain, () => SeeAll(shelf), centred: true);
        var grid = SettingsUI.Child(shelf.Slot, "Grid", new float2(0f, 1f), new float2(1f, 1f), float2.Zero, float2.Zero);
        shelf.Grid = new MarketGrid(dash, grid, OpenItem, wide: featured);
        _shelves.Add(shelf);
    }

    private void SeeAll(Shelf shelf)
    {
        _listFrom = shelf;
        _list = Feed.Shelf(_kind, shelf.Sort, shelf.Featured);
        _shelfPane?.ToTop();
        Enter(View.List);
    }

    private void Typed(string text)
    {
        string trimmed = text.Trim();
        if (trimmed == _searchText)
            return;
        _searchText = trimmed;
        _openOnLand = null;
        _shelfPane?.ToTop();
        // the stores page searches stores whatever is typed, anywhere else an @ in front does
        if (_view == View.Stores)
        {
            _drawn = -1;
            return;
        }
        _listFrom = null;
        _list = Searching && !AtSearch ? Feed.Found(_kind, _searchText) : null;
        Enter(Searching ? View.List : View.Shelves);
    }

    private void SearchNow()
    {
        if (StoresShown)
            OpenExactStore();
        else if (Searching)
            _list = Feed.Found(_kind, _searchText);
        _drawn = -1;
    }

    private void ClearSearch()
    {
        _searchText = string.Empty;
        _head?.Clear();
        if (_view == View.List && _listFrom == null)
            _list = null;
    }

    private void LayBrowse(float width, float height)
    {
        _browseWidth = width;
        if (_head == null)
            return;
        _head.Layout(width);
        float top = PadTop + _head.Height + Gap;
        SettingsUI.SetOffsets(SettingsUI.Rect(_head.Slot), new float2(Side, -(PadTop + _head.Height)), new float2(-Side, -PadTop));
        top = LaySorts(top, width);
        SettingsUI.SetOffsets(SettingsUI.Rect(_shelfPane!.Slot), new float2(Side, 0f), new float2(-Side, -top));
        SettingsUI.SetOffsets(SettingsUI.Rect(_note!.Slot), new float2(Side, 0f), new float2(-Side, -top));
        DrawBrowse(Feed, MathF.Max(40f, height - top));
    }

    private void PollBrowse(MarketFeed feed, bool changed)
    {
        PaintCoins();
        if (changed)
            DrawBrowse(feed, -1f);
        foreach (var shelf in _shelves)
            shelf.Grid.Refresh();
        _listGrid?.Refresh();
        _storeResults?.Refresh();
    }

    private void PaintCoins()
    {
        if (_coins == null || _head == null)
            return;
        // the big menu has the chip in its own header already
        ListingStyle.SetActive(_coins.Slot, MarketCoins.Offered && !InMenu && _view is View.Shelves or View.List or View.Stores);
        string amount = MarketCoins.Shown;
        if (_coins.Word != amount)
        {
            _coins.Set(LocaleText.Plain(amount));
            _head.Relay();
        }
        _coins.SetTip(MarketCoins.Tip);
    }

    // height -1 keeps the pane's last height
    private void DrawBrowse(MarketFeed feed, float height)
    {
        if (_head == null || _shelfPane == null || _browseWidth <= 1f)
            return;
        float before = _head.Height;
        if (StoresShown)
            DrawStores(feed);
        else if (_view == View.List && _list != null)
            DrawList(feed, _list);
        else
            DrawShelves(feed);
        if (_head.Height != before)
            _laidFor = default;
        if (height > 0f)
            _paneHeight = height;
    }

    private float _paneHeight = 400f;

    private void DrawShelves(MarketFeed feed)
    {
        _head!.Set(MarketLook.Many(_kind).Resolve(), MarketLook.LineOf(_kind).Resolve(), back: false);
        PaintCoins();
        ShowStoreParts(false);
        ListingStyle.SetActive(_shelvesHost!, true);
        ListingStyle.SetActive(_listHost!, false);
        int ready = 0, loading = 0, offline = 0, signedOut = 0;
        foreach (var shelf in _shelves)
        {
            shelf.Listing = feed.Shelf(_kind, shelf.Sort, shelf.Featured);
            var list = shelf.Listing;
            if (list.State == MarketFeed.State.Ready && list.Cards.Count > 0)
                ready++;
            switch (list.State)
            {
                case MarketFeed.State.Loading:
                    loading++;
                    break;
                case MarketFeed.State.Offline:
                    offline++;
                    break;
                case MarketFeed.State.SignedOut:
                    signedOut++;
                    break;
            }
        }
        // nothing in yet, the shelves stand there grey so the page doesnt jump when they land
        bool waiting = ready == 0 && loading > 0 && signedOut == 0;
        float top = 0f;
        foreach (var shelf in _shelves)
        {
            var list = shelf.Listing!;
            bool shown = waiting || list.State == MarketFeed.State.Ready && list.Cards.Count > 0;
            ListingStyle.SetActive(shelf.Slot, shown);
            if (!shown)
                continue;
            float seeAll = MathF.Max(SeeAllWidth, BigAction.WidthFor(shelf.SeeAll.Word) + 4f);
            SettingsUI.SetOffsets(SettingsUI.Rect(shelf.SeeAll.Slot), new float2(-seeAll, -32f), new float2(0f, -2f));
            SettingsUI.SetOffsets(SettingsUI.Rect(shelf.Head.Slot), new float2(0f, -ShelfHead), new float2(-(seeAll + 8f), 0f));
            SettingsUI.SetOffsets(SettingsUI.Rect(shelf.Under.Slot), new float2(0f, -(ShelfHead + ShelfLine)), new float2(-(seeAll + 8f), -ShelfHead));
            float gridTop = ShelfHead + ShelfLine + 10f;
            float grid = waiting ? shelf.Grid.LayBlank(_kind, _browseWidth) : shelf.Grid.Lay(list.Cards, feed, _browseWidth, rows: 1);
            ListingStyle.SetActive(shelf.SeeAll.Slot, !waiting && list.Total > shelf.Grid.Columns);
            SettingsUI.Place(shelf.Grid.Slot, 0f, gridTop, _browseWidth, grid);
            SettingsUI.Place(shelf.Slot, 0f, top, _browseWidth, gridTop + grid);
            top += gridTop + grid + ShelfGap;
        }
        float tall = MathF.Max(0f, top - ShelfGap + 6f);
        SettingsUI.Place(_shelvesHost!, 0f, 0f, _browseWidth, tall);
        _shelfPane!.SetHeight(tall, _paneHeight);
        bool any = ready > 0 || waiting;
        ListingStyle.SetActive(_shelfPane.Slot, any);
        ListingStyle.SetActive(_note!.Slot, !any);
        if (any)
            return;
        if (signedOut > 0)
            _note.Say(MarketLocale.SignedOut, "market", MarketLocale.SignIn, SignIn);
        else if (offline > 0)
            _note.Say(MarketLocale.Offline, "alert", MarketLocale.Again, AgainShelves);
        else
            _note.Say(MarketLook.EmptyOf(_kind), MarketLook.IconOf(_kind));
    }

    private void AgainShelves()
    {
        foreach (var shelf in _shelves)
        {
            if (shelf.Listing != null)
                Feed.Again(shelf.Listing);
        }
    }

    private void DrawList(MarketFeed feed, MarketFeed.Listing list)
    {
        if (_listFrom is { } from)
            _head!.Set(from.Word.Resolve(), MarketLook.Many(_kind).Resolve() + "  ·  " + from.Line.Resolve(), back: true);
        else
            _head!.Set(MarketLocale.Results(_searchText).Resolve(), MarketLocale.ResultsLine.Resolve(), back: false);
        PaintCoins();
        ShowStoreParts(false);
        ListingStyle.SetActive(_shelvesHost!, false);
        ListingStyle.SetActive(_listHost!, true);
        bool any = list.State == MarketFeed.State.Ready && list.Cards.Count > 0;
        ListingStyle.SetActive(_shelfPane!.Slot, any);
        ListingStyle.SetActive(_note!.Slot, !any);
        if (!any)
        {
            switch (list.State)
            {
                case MarketFeed.State.Loading:
                    _note.Say(Searching ? MarketLocale.Searching : MarketLocale.Loading, Searching ? "inspect" : "market");
                    break;
                case MarketFeed.State.Offline:
                    _note.Say(MarketLocale.Offline, "alert", MarketLocale.Again, () => Feed.Again(list));
                    break;
                case MarketFeed.State.SignedOut:
                    _note.Say(MarketLocale.SignedOut, "market", MarketLocale.SignIn, SignIn);
                    break;
                default:
                    _note.Say(Searching ? MarketLocale.NoResults(_searchText) : MarketLook.EmptyOf(_kind), Searching ? "inspect" : MarketLook.IconOf(_kind));
                    break;
            }
            return;
        }
        float grid = _listGrid!.Lay(list.Cards, feed, _browseWidth);
        SettingsUI.Place(_listGrid.Slot, 0f, 0f, _browseWidth, grid);
        bool more = list.More;
        ListingStyle.SetActive(_more!.Slot, more);
        float tall = grid + 6f;
        if (more)
        {
            SettingsUI.SetOffsets(SettingsUI.Rect(_more.Slot), new float2(-90f, -(grid + 16f + BigAction.Height)), new float2(90f, -(grid + 16f)));
            tall = grid + 16f + BigAction.Height + 8f;
        }
        SettingsUI.Place(_listHost!, 0f, 0f, _browseWidth, tall);
        _shelfPane.SetHeight(tall, _paneHeight);
    }

    private void OpenItem(MarketCard card)
    {
        if (_view is View.Shelves or View.List)
            _before = _view;
        ShowItem(card);
        Enter(View.Item);
    }
}
