// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Helio.UI;
using Helio.UI.Listing;
using Lumora.Core.Assets;
using Lumora.Core.Math;

namespace Lumora.Core.Components.UI;

internal sealed class SettingsFoldTemplate : ListingRowTemplate
{
    private const float Chevron = 14f;

    private readonly SettingsFonts _fonts;
    private readonly Func<string, bool> _isOpen;
    private readonly Action<string> _toggle;
    private readonly Func<string, IAssetProvider<TextureAsset>?> _icons;

    public SettingsFoldTemplate(SettingsFonts fonts, Func<string, bool> isOpen, Action<string> toggle, Func<string, IAssetProvider<TextureAsset>?> icons)
    {
        _fonts = fonts;
        _isOpen = isOpen;
        _toggle = toggle;
        _icons = icons;
    }

    public override float Height => SettingsMetrics.RowHeight;
    public override bool UsesRowBackground => false;
    public override void ConfigureRow(Slot row, ListingStyle style) { }

    public override ListingRow Build(ListingView view, UIBuilder builder, Slot row)
    {
        var panel = SettingsUI.Panel(row, DashTheme.GlassCard, DashTheme.Outline, DashTheme.RadiusControl);
        var button = row.AttachComponent<Button>();
        var text = SettingsUI.Label(row, "Label", _fonts.Medium, DashTheme.FontBody, DashTheme.Text,
            TextHorizontalAlignment.Left, float2.Zero, float2.One,
            new float2(SettingsMetrics.RowInset, 0f), new float2(-(SettingsMetrics.RowInset + Chevron + 12f), 0f));
        text.HitTarget.Value = false;
        var glyphSlot = SettingsUI.Child(row, "Chevron", new float2(1f, 0.5f), new float2(1f, 0.5f),
            new float2(-(SettingsMetrics.RowInset + Chevron), -Chevron * 0.5f), new float2(-SettingsMetrics.RowInset, Chevron * 0.5f));
        var glyph = glyphSlot.AttachComponent<Image>();
        glyph.PreserveAspect.Value = true;
        glyph.HitTarget.Value = false;
        glyph.Tint.Value = DashTheme.TextDim;
        var foldRow = new FoldRow { Panel = panel, Text = text, Glyph = glyph, IsOpen = _isOpen, Shut = _icons("forward"), Opened = _icons("chevron-down") };
        button.HoverEntered += _ => foldRow.SetHovered(true);
        button.HoverExited += _ => foldRow.SetHovered(false);
        button.Clicked += (_, _) =>
        {
            if (foldRow.Item?.Tag is string category)
                _toggle(category);
        };
        return foldRow;
    }

    private sealed class FoldRow : ListingRow
    {
        public required RoundedPanel Panel;
        public required Text Text;
        public required Image Glyph;
        public required Func<string, bool> IsOpen;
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
            ListingStyle.SetText(Text, item.Label);
            Repaint();
        }

        private void Repaint()
        {
            bool open = Item?.Tag is string category && IsOpen(category);
            SettingsUI.SetPaint(Panel, open ? DashTheme.AccentSoft : _hovered ? DashTheme.GlassCardHover : DashTheme.GlassCard,
                open ? DashTheme.Accent.WithAlpha(0.6f) : DashTheme.Outline);
            ListingStyle.SetTextColor(Text, open ? DashTheme.Text : DashTheme.TextDim);
            SettingsUI.SetTint(Glyph, open ? DashTheme.Accent : DashTheme.TextDim);
            var icon = open ? Opened : Shut;
            if (icon != null && !ReferenceEquals(Glyph.Texture.Target, icon))
                Glyph.Texture.Target = icon;
        }
    }
}
