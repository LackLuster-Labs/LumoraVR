// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Helio.UI;
using Helio.UI.Listing;
using Lumora.Core.Assets;
using Lumora.Core.Math;

namespace Lumora.Core.Components.UI;

internal sealed class SettingsPageCardsTemplate : ListingRowTemplate
{
    private const float Least = 64f;
    private const float Pad = 11f;
    private const float Side = 16f;
    private const float Tile = 36f;
    private const float Glyph = 19f;
    private const float Arrow = 12f;
    private const float Gap = 10f;
    private const float NameSize = 15f;
    private const float NameGap = 1f;
    private const float WordsLeft = Side + Tile + 14f;
    private const float WordsRight = Side + Arrow + 12f;

    private static readonly color Hue = ActionColour.Of(ActionColour.Settings);

    private readonly SettingsFonts _fonts;
    private readonly SettingsRowFit _fit;
    private readonly Action<string> _open;
    private readonly Func<string, IAssetProvider<TextureAsset>?> _icons;

    public SettingsPageCardsTemplate(SettingsFonts fonts, SettingsRowFit fit, Action<string> open, Func<string, IAssetProvider<TextureAsset>?> icons)
    {
        _fonts = fonts;
        _fit = fit;
        _open = open;
        _icons = icons;
    }

    public override bool UsesRowBackground => false;
    public override void ConfigureRow(Slot row, ListingStyle style) { }

    private float CardWidth(int places) => (_fit.Inner + SettingsMetrics.RowInset * 2f - Gap * (places - 1)) / places;

    private (float Name, float Line) WordsOf(SettingsPage page, float width)
    {
        float room = width - WordsLeft - WordsRight;
        return (_fit.Block(_fonts.Strong, page.Title.Resolve(), NameSize * EngineSettings.TextScale, room), _fit.Block(_fonts.Body, page.CardLine, SettingsMetrics.RowHintSize, room));
    }

    public override float HeightFor(ListingItem item)
    {
        if (item is not SettingsLine line)
            return Least;
        float width = CardWidth(line.Places), height = Least;
        foreach (var each in line.Items)
        {
            if (each.Tag is SettingsPage page && WordsOf(page, width) is var words)
                height = MathF.Max(height, words.Name + NameGap + words.Line + Pad * 2f);
        }
        return height;
    }

    public override ListingRow Build(ListingView view, UIBuilder builder, Slot row) => new CardsRow { Template = this };

    private sealed class Card
    {
        public required Slot Slot;
        public required RoundedPanel Panel;
        public required Image Glyph;
        public required Text Name;
        public required Text Line;
        public SettingsPage? Page;
        public bool Hovered;

        public void Paint() => SettingsUI.SetPaint(Panel, Hovered ? DashTheme.Surface : BigPaint.Card, Hovered ? BigPaint.OnRim(Hue) : BigPaint.CardRim);
    }

    private sealed class CardsRow : ListingRow
    {
        public required SettingsPageCardsTemplate Template;
        private readonly Card?[] _cards = new Card?[2];
        private ListingItem? _tallFor;
        private float _tall;

        private Card Add()
        {
            var fonts = Template._fonts;
            var slot = SettingsUI.Child(Slot, "Card", float2.Zero, float2.One, float2.Zero, float2.Zero);
            var panel = SettingsUI.Panel(slot, BigPaint.Card, BigPaint.CardRim, SettingsMetrics.CardRadius);
            var middle = new float2(0f, 0.5f);
            var tile = SettingsUI.Child(slot, "Tile", middle, middle, new float2(Side, -Tile * 0.5f), new float2(Side + Tile, Tile * 0.5f));
            SettingsUI.Panel(tile, BigPaint.Mix(DashTheme.Panel, Hue, 0.18f), color.Transparent, 10f);
            var glyph = AddGlyph(tile, "Glyph", new float2(0.5f, 0.5f), new float2(-SettingsPageCardsTemplate.Glyph * 0.5f, -SettingsPageCardsTemplate.Glyph * 0.5f), SettingsPageCardsTemplate.Glyph, Hue);
            var arrow = AddGlyph(slot, "Arrow", new float2(1f, 0.5f), new float2(-(Side + Arrow), -Arrow * 0.5f), Arrow, BigPaint.RowGlyph);
            arrow.Texture.Target = Template._icons("forward")!;
            var name = SettingsUI.Label(slot, "Name", fonts.Strong, NameSize, DashTheme.Text, TextHorizontalAlignment.Left,
                middle, new float2(1f, 0.5f), float2.Zero, float2.Zero);
            var line = SettingsUI.Label(slot, "Line", fonts.Body, SettingsMetrics.HintSize, BigPaint.RowGlyph, TextHorizontalAlignment.Left,
                middle, new float2(1f, 0.5f), float2.Zero, float2.Zero);
            foreach (var text in new[] { name, line })
            {
                text.WordWrap.Value = true;
                text.Ellipsis.Value = false;
                text.HitTarget.Value = false;
            }
            var card = new Card { Slot = slot, Panel = panel, Glyph = glyph, Name = name, Line = line };
            var button = slot.AttachComponent<RoundedButton>();
            button.CornerRadius.Value = SettingsMetrics.CardRadius;
            button.HoverEntered += _ => { card.Hovered = true; card.Paint(); };
            button.HoverExited += _ => { card.Hovered = false; card.Paint(); };
            button.Clicked += (_, _) =>
            {
                if (card.Page != null)
                    Template._open(card.Page.Path);
            };
            return card;
        }

        public override void Bind(ListingItem item)
        {
            if (item is not SettingsLine line)
                return;
            float width = Template.CardWidth(line.Places);
            for (int i = 0; i < _cards.Length; i++)
            {
                var page = i < line.Items.Count ? line.Items[i].Tag as SettingsPage : null;
                if (page != null)
                    Show(_cards[i] ??= Add(), page, i / (float)line.Places, (i + 1) / (float)line.Places, width);
                if (_cards[i] is { } card)
                    ListingStyle.SetActive(card.Slot, page != null);
            }
            // live card text can change height when a device comes or goes
            float tall = Template.HeightFor(item);
            if (ReferenceEquals(_tallFor, item) && tall != _tall)
                Template._fit.MarkStale();
            _tallFor = item;
            _tall = tall;
        }

        private void Show(Card card, SettingsPage page, float from, float to, float width)
        {
            card.Page = page;
            var rect = SettingsUI.Rect(card.Slot);
            SettingsUI.SetAnchors(rect, new float2(from, 0f), new float2(to, 1f));
            SettingsUI.SetOffsets(rect, new float2(Gap * from, 0f), new float2(-Gap * (1f - to), 0f));
            ListingStyle.SetText(card.Name, page.Title.Resolve());
            ListingStyle.SetText(card.Line, page.CardLine);
            var words = Template.WordsOf(page, width);
            float half = (words.Name + NameGap + words.Line) * 0.5f;
            SettingsUI.SetOffsets(SettingsUI.Rect(card.Name.Slot), new float2(WordsLeft, half - words.Name), new float2(-WordsRight, half));
            SettingsUI.SetOffsets(SettingsUI.Rect(card.Line.Slot), new float2(WordsLeft, -half), new float2(-WordsRight, words.Line - half));
            var icon = Template._icons(page.Icon);
            if (icon != null && !ReferenceEquals(card.Glyph.Texture.Target, icon))
                card.Glyph.Texture.Target = icon;
            card.Paint();
        }

        private static Image AddGlyph(Slot parent, string name, in float2 anchor, in float2 from, float size, in color tint)
        {
            var image = SettingsUI.Child(parent, name, anchor, anchor, from, from + new float2(size, size)).AttachComponent<Image>();
            image.PreserveAspect.Value = true;
            image.HitTarget.Value = false;
            image.Tint.Value = tint;
            return image;
        }

        public override void Unbind() => _tallFor = null;
    }
}
