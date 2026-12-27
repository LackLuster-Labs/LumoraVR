// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Helio.UI.Listing;
using Lumora.Core.Math;
using Lumora.Nexus.Cloud.Cdn;

namespace Lumora.Core.Components.UI;

// store tiles flowed into rows, the pane around it scrolls
internal sealed class MarketStoreGrid
{
    private const float TileLeast = 250f;
    private const int MostColumns = 4;

    public readonly Slot Slot;
    private readonly Dashboard _dash;
    private readonly Action<MarketStoreCard> _open;
    private readonly List<MarketStoreTile> _tiles = new();

    public MarketStoreGrid(Dashboard dash, Slot host, Action<MarketStoreCard> open)
    {
        Slot = host;
        _dash = dash;
        _open = open;
    }

    // gives back the height used
    public float Lay(IReadOnlyList<MarketStoreCard> cards, MarketFeed feed, float width)
    {
        int columns = System.Math.Clamp((int)((width + MarketGrid.Gap) / (TileLeast + MarketGrid.Gap)), 1, MostColumns);
        float wide = (width - MarketGrid.Gap * (columns - 1)) / columns;
        while (_tiles.Count < cards.Count)
            _tiles.Add(new MarketStoreTile(_dash, SettingsUI.Child(Slot, "Store" + _tiles.Count, new float2(0f, 1f), new float2(0f, 1f), float2.Zero, float2.Zero), _open));
        for (int i = 0; i < _tiles.Count; i++)
        {
            var tile = _tiles[i];
            bool shown = i < cards.Count;
            ListingStyle.SetActive(tile.Slot, shown);
            if (!shown)
                continue;
            SettingsUI.Place(tile.Slot, i % columns * (wide + MarketGrid.Gap), i / columns * (MarketStoreTile.Height + MarketGrid.Gap), wide, MarketStoreTile.Height);
            tile.Bind(cards[i], feed);
        }
        int rows = (cards.Count + columns - 1) / columns;
        return rows == 0 ? 0f : rows * (MarketStoreTile.Height + MarketGrid.Gap) - MarketGrid.Gap;
    }

    public void Refresh()
    {
        foreach (var tile in _tiles)
        {
            if (tile.Slot.ActiveSelf.Value)
                tile.RefreshPicture();
        }
    }
}
