// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Collections.Generic;
using Helio.UI;
using Helio.UI.Listing;
using Lumora.Core.Math;

namespace Lumora.Core.Components.UI.Worlds;

internal sealed class SheetTilesTemplate : ListingRowTemplate
{
    private const float Pad = 23f;
    private const float NameTall = 19f;
    private const float LineTall = 16f;
    private const float Beside = 12f + Sign + 11f;
    private const float Gap = 8f;
    private const float Least = 196f;
    private const float Sign = 34f;

    private readonly Dashboard _dash;
    private readonly SettingsFonts _fonts;
    private readonly SettingsRowFit _fit;

    public SheetTilesTemplate(Dashboard dash, SettingsFonts fonts, SettingsRowFit fit)
    {
        _dash = dash;
        _fonts = fonts;
        _fit = fit;
    }

    public override bool UsesRowBackground => false;

    public override void ConfigureRow(Slot row, ListingStyle style)
    {
    }

    private float Width => _fit.Measured ? _fit.Width : 860f;

    // evens out the lines, three tiles over one looks like a mistake
    private int ColumnsFor(int count)
    {
        int columns = System.Math.Clamp((int)((Width + Gap) / (Least + Gap)), 1, System.Math.Max(1, count));
        int lines = (count + columns - 1) / columns;
        return (count + lines - 1) / lines;
    }

    private int WordLines(SheetTiles tiles, int columns)
    {
        float room = (Width - Gap * (columns - 1)) / columns - Beside - 10f;
        int most = 1;
        foreach (var (_, _, line, _) in tiles.Options)
            most = System.Math.Max(most, _fit.MeasureLines(_fonts.Body, line, DashTheme.FontLabel, room));
        return most;
    }

    private static float TallOf(int lines) => Pad + NameTall + 4f + lines * LineTall;

    public override float HeightFor(ListingItem item)
    {
        int count = item is SheetTiles tiles ? tiles.Options.Count : 1;
        int columns = ColumnsFor(count);
        int lines = (count + columns - 1) / columns;
        return lines * TallOf(item is SheetTiles shown ? WordLines(shown, columns) : 1) + (lines - 1) * Gap;
    }

    public override ListingRow Build(ListingView view, UIBuilder builder, Slot row) => new TilesRow { Owner = this, Host = row };

    private sealed class Tile
    {
        public Slot Slot = null!;
        public RoundedPanel Plate = null!;
        public RoundedPanel SignPlate = null!;
        public Image Glyph = null!;
        public Text Name = null!;
        public Text Line = null!;
        public bool Hovered;
        public bool Picked;
    }

    internal sealed class TilesRow : ListingRow
    {
        public required SheetTilesTemplate Owner;
        public required Slot Host;
        private readonly List<Tile> _tiles = new();

        public Slot? SlotOf(int index) => index < _tiles.Count ? _tiles[index].Slot : null;

        private Tile Make(int index)
        {
            var tile = new Tile { Slot = SettingsUI.Child(Host, "Tile" + index, float2.Zero, float2.Zero, float2.Zero, float2.Zero) };
            tile.Slot.AttachComponent<DrawBatchRoot>();
            tile.Plate = SettingsUI.Panel(tile.Slot, BigPaint.Card, BigPaint.CardRim, SettingsMetrics.CardRadius);
            var middle = new float2(0f, 0.5f);
            var sign = SettingsUI.Child(tile.Slot, "Sign", middle, middle, new float2(12f, -Sign * 0.5f), new float2(12f + Sign, Sign * 0.5f));
            tile.SignPlate = SettingsUI.Panel(sign, DashTheme.Field, color.Transparent, 9f);
            tile.Glyph = SettingsUI.Child(sign, "Glyph", new float2(0.5f, 0.5f), new float2(0.5f, 0.5f), new float2(-9f, -9f), new float2(9f, 9f)).AttachComponent<Image>();
            tile.Glyph.PreserveAspect.Value = true;
            tile.Glyph.HitTarget.Value = false;
            tile.Name = SettingsUI.Label(tile.Slot, "Name", Owner._fonts.Medium, 14f, DashTheme.Text, TextHorizontalAlignment.Left,
                new float2(0f, 1f), new float2(1f, 1f), new float2(Beside, -(Pad * 0.5f + 1f + NameTall)), new float2(-10f, -(Pad * 0.5f + 1f))).Shrinks();
            tile.Line = SettingsUI.Label(tile.Slot, "Line", Owner._fonts.Body, DashTheme.FontLabel, DashTheme.TextMuted, TextHorizontalAlignment.Left,
                float2.Zero, new float2(1f, 1f), new float2(Beside, 4f), new float2(-10f, -(Pad * 0.5f + NameTall + 3f)));
            tile.Line.WordWrap.Value = true;
            tile.Line.VerticalAlignment.Value = TextVerticalAlignment.Top;
            tile.Name.HitTarget.Value = tile.Line.HitTarget.Value = false;
            var button = tile.Slot.AttachComponent<RoundedButton>();
            button.CornerRadius.Value = SettingsMetrics.CardRadius;
            button.Clicked += (_, _) =>
            {
                if (Item is not SheetTiles tiles || index >= tiles.Options.Count)
                    return;
                tiles.Write(tiles.Options[index].Id);
                if (Item != null)
                    Bind(Item);
            };
            button.HoverEntered += _ => { tile.Hovered = true; Paint(tile); };
            button.HoverExited += _ => { tile.Hovered = false; Paint(tile); };
            return tile;
        }

        public override void Bind(ListingItem item)
        {
            if (item is not SheetTiles tiles)
                return;
            int count = tiles.Options.Count, columns = Owner.ColumnsFor(count);
            float tall = TallOf(Owner.WordLines(tiles, columns));
            float wide = (Owner.Width - Gap * (columns - 1)) / columns;
            string picked = tiles.Read();
            while (_tiles.Count < count)
                _tiles.Add(Make(_tiles.Count));
            for (int i = 0; i < _tiles.Count; i++)
            {
                var tile = _tiles[i];
                ListingStyle.SetActive(tile.Slot, i < count);
                if (i >= count)
                    continue;
                var (id, name, line, icon) = tiles.Options[i];
                SettingsUI.Place(tile.Slot, i % columns * (wide + Gap), i / columns * (tall + Gap), wide, tall);
                var texture = Owner._dash.IconProvider(icon);
                if (!ReferenceEquals(tile.Glyph.Texture.Target, texture))
                    tile.Glyph.Texture.Target = texture;
                ListingStyle.SetText(tile.Name, name);
                ListingStyle.SetText(tile.Line, line);
                tile.Picked = id == picked;
                Paint(tile);
            }
        }

        private static void Paint(Tile tile)
        {
            if (tile.Plate.IsDestroyed)
                return;
            var hue = ActionColour.Of(ActionColour.NewWorld);
            SettingsUI.SetPaint(tile.Plate, tile.Picked ? BigPaint.On(hue, tile.Hovered) : tile.Hovered ? BigPaint.CardHover : BigPaint.Card, tile.Picked ? BigPaint.OnRim(hue) : BigPaint.CardRim);
            SettingsUI.SetFill(tile.SignPlate, tile.Picked ? BigPaint.On(hue, true) : DashTheme.Field);
            SettingsUI.SetTint(tile.Glyph, tile.Picked ? DashTheme.Text : BigPaint.RowGlyph);
        }

        public override void Unbind()
        {
        }
    }
}
