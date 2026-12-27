// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Helio.UI;
using Helio.UI.Listing;
using Lumora.Core.Components.UI.Worlds;
using Lumora.Core.Localization;
using Lumora.Core.Math;
using Lumora.Nexus.Cloud.Cdn;

namespace Lumora.Core.Components.UI;

// the stores page off the side list, and an @ in the market search box looking for stores from any page. both share the
// browse head and pane, only the stores page gets the sort chips
public sealed partial class MarketScreen
{
    private static readonly string[] StoreSorts = { MarketStoreSorts.New, MarketStoreSorts.Popular, MarketStoreSorts.Name };

    private Slot? _sortHost;
    private readonly List<PickChip> _sortChips = new();
    private string _storeSort = MarketStoreSorts.Popular;
    private MarketStoreGrid? _storeResults;
    private MarketFeed.StoreList? _storesFound;
    // Enter on a handle before its answer landed opens the store once it does
    private string? _openOnLand;
    private bool? _hintStores;

    private bool AtSearch => _searchText.StartsWith('@');
    private bool StoresShown => _view == View.Stores || _view == View.List && AtSearch;
    private string StoreText => _searchText.TrimStart('@').Trim();
    private string StoreSortNow => _view == View.Stores ? _storeSort : MarketStoreSorts.Popular;

    private void BuildStores(Dashboard dash)
    {
        _sortHost = SettingsUI.Child(_browseView!, "Sorts", new float2(0f, 1f), new float2(1f, 1f), float2.Zero, float2.Zero);
        AddSort(dash, MarketStoreSorts.New, MarketLocale.StoresNewest);
        AddSort(dash, MarketStoreSorts.Popular, MarketLocale.StoresPopular);
        AddSort(dash, MarketStoreSorts.Name, MarketLocale.StoresName);
        _sortHost.ActiveSelf.Value = false;
        _storeResults = new MarketStoreGrid(dash, SettingsUI.Child(_listHost!, "Stores", new float2(0f, 1f), new float2(1f, 1f), float2.Zero, float2.Zero), OpenStoreCard);
        _storeResults.Slot.ActiveSelf.Value = false;
    }

    private void AddSort(Dashboard dash, string sort, in LocaleText word)
    {
        var chip = new PickChip(dash, _sortHost!, "Sort" + _sortChips.Count, word.Resolve(), MarketLook.Hue, () =>
        {
            _storeSort = sort;
            _shelfPane?.ToTop();
            _drawn = -1;
        });
        _sortChips.Add(chip);
    }

    public void OpenStores()
    {
        bool same = _view == View.Stores && !Searching;
        ClearSearch();
        _list = null;
        _listFrom = null;
        Enter(View.Stores);
        if (same)
            _shelfPane?.ToTop();
    }

    private void OpenStoreCard(MarketStoreCard card)
    {
        _openOnLand = null;
        OpenStore(card.Id);
    }

    // a typed handle that is a store's handle exactly goes straight to that store
    private void OpenExactStore()
    {
        string handle = StoreText;
        if (handle.Length == 0)
            return;
        var list = Feed.Stores(handle, StoreSortNow);
        var hit = list.Cards.Find(c => string.Equals(c.Handle, handle, StringComparison.OrdinalIgnoreCase));
        if (hit != null)
            OpenStoreCard(hit);
        else
            _openOnLand = list.State == MarketFeed.State.Loading || list.Reading ? handle : null;
    }

    private void ShowStoreParts(bool stores)
    {
        ListingStyle.SetActive(_storeResults!.Slot, stores);
        ListingStyle.SetActive(_listGrid!.Slot, !stores);
        ListingStyle.SetActive(_sortHost!, stores && _view == View.Stores);
        bool hint = stores && _view == View.Stores;
        if (_hintStores != hint && _head?.Search is { } box)
        {
            _hintStores = hint;
            LocaleTextRegistry.Bind(box.Placeholder, hint ? MarketLocale.StoresSearch : MarketLocale.SearchAt);
        }
    }

    // under the head on the stores page only. gives back where the pane starts
    private float LaySorts(float top, float width)
    {
        if (_view != View.Stores || _sortHost == null)
            return top;
        float tall = PickChip.Flow(_sortChips, 0f, 0f, width);
        SettingsUI.SetOffsets(SettingsUI.Rect(_sortHost), new float2(Side, -(top + tall)), new float2(-Side, -top));
        return top + tall + Gap;
    }

    private void DrawStores(MarketFeed feed)
    {
        bool page = _view == View.Stores;
        string text = StoreText;
        if (page)
            _head!.Set(MarketLocale.Stores.Resolve(), MarketLocale.StoresLine.Resolve(), back: false);
        else
            _head!.Set(MarketLocale.Results(_searchText).Resolve(), MarketLocale.StoresFound.Resolve(), back: false);
        PaintCoins();
        ShowStoreParts(true);
        for (int i = 0; i < _sortChips.Count; i++)
            _sortChips[i].Pick(StoreSorts[i] == _storeSort);
        ListingStyle.SetActive(_shelvesHost!, false);
        ListingStyle.SetActive(_listHost!, true);

        var list = Feed.Stores(text, StoreSortNow);
        _storesFound = list;
        if (_openOnLand != null && list.State != MarketFeed.State.Loading && !list.Reading)
        {
            string wanted = _openOnLand;
            _openOnLand = null;
            var hit = list.Cards.Find(c => string.Equals(c.Handle, wanted, StringComparison.OrdinalIgnoreCase));
            if (hit != null && string.Equals(wanted, text, StringComparison.OrdinalIgnoreCase))
            {
                OpenStoreCard(hit);
                return;
            }
        }
        bool any = list.State == MarketFeed.State.Ready && list.Cards.Count > 0;
        ListingStyle.SetActive(_shelfPane!.Slot, any);
        ListingStyle.SetActive(_note!.Slot, !any);
        if (!any)
        {
            switch (list.State)
            {
                case MarketFeed.State.Loading:
                    _note.Say(text.Length > 0 ? MarketLocale.Searching : MarketLocale.Loading, text.Length > 0 ? "inspect" : "market");
                    break;
                case MarketFeed.State.Offline:
                    _note.Say(MarketLocale.Offline, "alert", MarketLocale.Again, () => Feed.Again(list));
                    break;
                case MarketFeed.State.SignedOut:
                    _note.Say(MarketLocale.SignedOut, "market", MarketLocale.SignIn, SignIn);
                    break;
                default:
                    _note.Say(text.Length > 0 ? MarketLocale.StoresNone(text) : MarketLocale.StoresEmpty, text.Length > 0 ? "inspect" : "market");
                    break;
            }
            return;
        }
        float grid = _storeResults!.Lay(list.Cards, feed, _browseWidth);
        SettingsUI.Place(_storeResults.Slot, 0f, 0f, _browseWidth, grid);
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
}
