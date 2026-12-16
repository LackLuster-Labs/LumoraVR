// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Helio.UI;
using Helio.UI.Listing;
using Lumora.Core.Assets;
using Lumora.Core.Math;

namespace Lumora.Core.Components.UI;

// a category in the folded list, what is in it opens right under it
internal sealed class SettingsFoldTemplate : ListingRowTemplate
{
    private const float Chevron = 13f;
    private const float Icon = 17f;

    private static readonly color Hue = ActionColour.Of(ActionColour.Settings);

    private readonly SettingsFonts _fonts;
    private readonly Func<string, bool> _isOpen;
    private readonly Action<string> _toggle;
    private readonly Func<string, IAssetProvider<TextureAsset>?> _pictures;
    private readonly Func<string, IAssetProvider<TextureAsset>?> _icons;

    public SettingsFoldTemplate(SettingsFonts fonts, Func<string, bool> isOpen, Action<string> toggle,
        Func<string, IAssetProvider<TextureAsset>?> pictures, Func<string, IAssetProvider<TextureAsset>?> icons)
    {
        _fonts = fonts;
        _isOpen = isOpen;
        _toggle = toggle;
        _pictures = pictures;
        _icons = icons;
    }

    public override float Height => SettingsMetrics.RowHeight;
    public override bool Joined => true;
    public override bool UsesRowBackground => false;
    public override void ConfigureRow(Slot row, ListingStyle style) { }

    public override ListingRow Build(ListingView view, UIBuilder builder, Slot row)
    {
        var card = SettingsUI.Card(row);
        var button = row.AttachComponent<Button>();
        float inset = SettingsMetrics.RowInset;
        var picture = Glyph(row, "Picture", 0f, inset, Icon);
        var text = SettingsUI.Label(row, "Label", _fonts.Medium, SettingsMetrics.LabelSize, DashTheme.Text,
            TextHorizontalAlignment.Left, float2.Zero, float2.One,
            new float2(inset + Icon + 11f, 0f), new float2(-(inset + Chevron + 12f), 0f), shrinkToFit: true);
        text.HitTarget.Value = false;
        var arrow = Glyph(row, "Chevron", 1f, -(inset + Chevron), Chevron);
        var foldRow = new FoldRow { Template = this, Card = card, Text = text, Picture = picture, Arrow = arrow };
        arrow.Texture.Target = _icons("chevron-down")!;
        button.HoverEntered += _ => foldRow.SetHovered(true);
        button.HoverExited += _ => foldRow.SetHovered(false);
        button.Clicked += (_, _) =>
        {
            if (foldRow.Item?.Tag is string category)
                _toggle(category);
        };
        return foldRow;
    }

    private static Image Glyph(Slot row, string name, float side, float left, float size)
    {
        var anchor = new float2(side, 0.5f);
        var image = SettingsUI.Child(row, name, anchor, anchor, new float2(left, -size * 0.5f), new float2(left + size, size * 0.5f)).AttachComponent<Image>();
        image.PreserveAspect.Value = true;
        image.HitTarget.Value = false;
        image.Tint.Value = DashTheme.TextDim;
        return image;
    }

    private sealed class FoldRow : ListingRow
    {
        public required SettingsFoldTemplate Template;
        public required CardRow Card;
        public required Text Text;
        public required Image Picture;
        public required Image Arrow;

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
            ListingStyle.SetText(Text, item.Label);
            if (item.Tag is string category && Template._pictures(category) is { } picture && !ReferenceEquals(Picture.Texture.Target, picture))
                Picture.Texture.Target = picture;
            Repaint();
        }

        private void Repaint()
        {
            bool open = Item?.Tag is string category && Template._isOpen(category);
            SettingsUI.SetCard(Card, open ? BigPaint.On(Hue, _hovered) : _hovered ? DashTheme.Surface : BigPaint.Card, BigPaint.CardRim);
            SettingsUI.SetTint(Picture, open ? Hue : BigPaint.RowGlyph);
            SettingsUI.SetTint(Arrow, open ? DashTheme.Text : DashTheme.TextDim);
            if (Arrow.FlipVertical.Value != open)
                Arrow.FlipVertical.Value = open;
        }
    }
}
