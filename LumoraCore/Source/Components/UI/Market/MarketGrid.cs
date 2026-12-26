// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Helio.UI.Listing;
using Lumora.Core.Math;
using Lumora.Nexus.Cloud.Cdn;

namespace Lumora.Core.Components.UI;

// tiles flowed into rows inside a pane that does the scrolling. a page of the market is 24 cards, so no recycling games
internal sealed class MarketGrid
{
    public const float Gap = 12f;
    private const float TileLeast = 150f;
    private const float TileLeastNarrow = 128f;
    private const float NarrowUnder = 520f;
    private const float WideLeast = 290f;
    public const float WideHeight = 128f;
    private const int MostColumns = 7;

    public readonly Slot Slot;
    private readonly Dashboard _dash;
    private readonly Action<MarketCard> _open;
    private readonly bool _wide;
    private readonly List<MarketTile> _tiles = new();

    public int Columns { get; private set; } = 1;
    public float TileWidth { get; private set; }

    public MarketGrid(Dashboard dash, Slot host, Action<MarketCard> open, bool wide = false)
    {
        Slot = host;
        _dash = dash;
        _open = open;
        _wide = wide;
    }

    public static int ColumnsFor(float width, bool wide)
    {
        float least = wide ? WideLeast : width < NarrowUnder ? TileLeastNarrow : TileLeast;
        return System.Math.Clamp((int)((width + Gap) / (least + Gap)), 1, wide ? 3 : MostColumns);
    }

    // rows 0 lays every card, else no more than that many rows. gives back the height used
    public float Lay(IReadOnlyList<MarketCard> cards, MarketFeed feed, float width, int rows = 0)
    {
        Columns = ColumnsFor(width, _wide);
        TileWidth = (width - Gap * (Columns - 1)) / Columns;
        float tall = _wide ? WideHeight : MarketTile.HeightFor(TileWidth);
        int count = rows > 0 ? System.Math.Min(cards.Count, rows * Columns) : cards.Count;
        while (_tiles.Count < count)
            _tiles.Add(new MarketTile(_dash, SettingsUI.Child(Slot, "Tile" + _tiles.Count, new float2(0f, 1f), new float2(0f, 1f), float2.Zero, float2.Zero), _open, _wide));
        for (int i = 0; i < _tiles.Count; i++)
        {
            var tile = _tiles[i];
            bool shown = i < count;
            ListingStyle.SetActive(tile.Slot, shown);
            if (!shown)
                continue;
            SettingsUI.Place(tile.Slot, i % Columns * (TileWidth + Gap), i / Columns * (tall + Gap), TileWidth, tall);
            tile.Bind(cards[i], feed);
        }
        int laid = (count + Columns - 1) / Columns;
        return laid == 0 ? 0f : laid * (tall + Gap) - Gap;
    }

    public float LayBlank(string kind, float width)
    {
        Columns = ColumnsFor(width, _wide);
        TileWidth = (width - Gap * (Columns - 1)) / Columns;
        float tall = _wide ? WideHeight : MarketTile.HeightFor(TileWidth);
        while (_tiles.Count < Columns)
            _tiles.Add(new MarketTile(_dash, SettingsUI.Child(Slot, "Tile" + _tiles.Count, new float2(0f, 1f), new float2(0f, 1f), float2.Zero, float2.Zero), _open, _wide));
        for (int i = 0; i < _tiles.Count; i++)
        {
            var tile = _tiles[i];
            bool shown = i < Columns;
            ListingStyle.SetActive(tile.Slot, shown);
            if (!shown)
                continue;
            SettingsUI.Place(tile.Slot, i * (TileWidth + Gap), 0f, TileWidth, tall);
            tile.Blank(kind);
        }
        return tall;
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
