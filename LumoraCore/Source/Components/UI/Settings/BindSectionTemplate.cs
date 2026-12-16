// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Helio.UI;
using Helio.UI.Listing;
using Lumora.Core.Assets;
using Lumora.Core.Localization;
using Lumora.Core.Math;

namespace Lumora.Core.Components.UI;

internal sealed class BindSectionTemplate : SettingsRowTemplate
{
    private const float Arrow = 12f;
    private const float NameLeft = Arrow + 12f;

    private static readonly color OpenFill = BigPaint.Mix(BigPaint.Card, color.White, 0.035f);

    private readonly SettingsScreen _screen;
    private readonly Func<string, IAssetProvider<TextureAsset>?> _icons;

    public BindSectionTemplate(SettingsFonts fonts, SettingsScreen screen, Func<string, IAssetProvider<TextureAsset>?> icons) : base(fonts)
    {
        _screen = screen;
        _icons = icons;
    }

    public override float HeightFor(ListingItem item) => 42f;

    public override ListingRow Build(ListingView view, UIBuilder builder, Slot row)
    {
        var card = SettingsUI.Card(row);
        var button = row.AttachComponent<Button>();
        float inset = SettingsMetrics.RowInset;
        var glyphSlot = SettingsUI.Child(row, "Arrow", new float2(0f, 0.5f), new float2(0f, 0.5f),
            new float2(inset, -Arrow * 0.5f), new float2(inset + Arrow, Arrow * 0.5f));
        var glyph = glyphSlot.AttachComponent<Image>();
        glyph.PreserveAspect.Value = true;
        glyph.HitTarget.Value = false;
        var name = SettingsUI.Label(row, "Name", Fonts.Strong, SettingsMetrics.LabelSize, DashTheme.Text, TextHorizontalAlignment.Left,
            float2.Zero, float2.One, new float2(inset + NameLeft, 0f), new float2(-inset, 0f), shrinkToFit: true);
        name.HitTarget.Value = false;
        var count = SettingsUI.Label(row, "Count", Fonts.Body, SettingsMetrics.HintSize, DashTheme.TextDim, TextHorizontalAlignment.Right,
            float2.Zero, float2.One, new float2(inset, 0f), new float2(-inset, 0f), shrinkToFit: true);
        count.HitTarget.Value = false;
        var made = new SectionRow { Template = this, Card = card, Name = name, Count = count, Arrow = glyph, Shut = _icons("forward"), Opened = _icons("chevron-down") };
        button.HoverEntered += _ => made.SetHovered(true);
        button.HoverExited += _ => made.SetHovered(false);
        button.Clicked += (_, _) =>
        {
            if (made.Item?.Tag is BindSection section)
                _screen.ToggleSection(section);
        };
        return made;
    }

    private sealed class SectionRow : ListingRow
    {
        public required BindSectionTemplate Template;
        public required CardRow Card;
        public required Text Name;
        public required Text Count;
        public required Image Arrow;
        public IAssetProvider<TextureAsset>? Shut;
        public IAssetProvider<TextureAsset>? Opened;

        private bool _hovered;

        public void SetHovered(bool value)
        {
            if (_hovered == value)
                return;
            _hovered = value;
            Repaint();
        }

        public override void Bind(ListingItem item)
        {
            ListingStyle.SetText(Name, item.Label);
            if (item.Tag is BindSection section)
            {
                ListingStyle.SetText(Count, (section.Changed > 0
                    ? "Binds.CountChanged".AsLocale("{0, plural, one {# bind} other {# binds}}, {1} changed", section.Shown, section.Changed)
                    : "Binds.Count".AsLocale("{0, plural, one {# bind} other {# binds}}", section.Shown)).Resolve());
                ListingStyle.SetTextColor(Count, section.Changed > 0 ? DashTheme.AccentHover : BigPaint.RowGlyph);
                Split(item.Label, Count.Content.Value ?? string.Empty);
            }
            Repaint();
        }

        private void Split(string name, string count)
        {
            if (Template.Fit is not { Measured: true } fit)
                return;
            float inset = SettingsMetrics.RowInset;
            float room = fit.Width - inset * 2f - NameLeft - SettingsMetrics.ValueGap;
            float wide = fit.MeasureWidth(Template.Fonts.Strong, name, SettingsMetrics.LabelSize) + 2f;
            float counted = MathF.Min(fit.MeasureWidth(Template.Fonts.Body, count, SettingsMetrics.HintSize) + 2f, MathF.Max(room - wide, room * 0.3f));
            SettingsUI.SetOffsets(SettingsUI.Rect(Name.Slot), new float2(inset + NameLeft, 0f), new float2(-(inset + counted + SettingsMetrics.ValueGap), 0f));
            SettingsUI.SetOffsets(SettingsUI.Rect(Count.Slot), new float2(fit.Width - inset - counted, 0f), new float2(-inset, 0f));
        }

        private void Repaint()
        {
            bool open = Item?.Tag is BindSection section && (section.Open || section.Sheet.Search.Length > 0);
            SettingsUI.SetCard(Card, _hovered ? DashTheme.Surface : open ? OpenFill : BigPaint.Card, BigPaint.CardRim);
            SettingsUI.SetTint(Arrow, open ? DashTheme.AccentHover : DashTheme.TextDim);
            var icon = open ? Opened : Shut;
            if (icon != null && !ReferenceEquals(Arrow.Texture.Target, icon))
                Arrow.Texture.Target = icon;
        }
    }
}
