// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Helio.UI;
using Helio.UI.Listing;
using Lumora.Core.Assets;
using Lumora.Core.Math;

namespace Lumora.Core.Components.UI;

// same look as BigSideList. the open page sits under its category, so the category stays lit a little while one
// of its pages is open
internal sealed class SettingsNavTemplate : ListingRowTemplate
{
    private const float Inset = 12f;
    private const float Icon = 17f;
    private const float WordLeft = Inset + Icon + 10f;
    private const float Radius = 9f;

    private static readonly color Hue = ActionColour.Of(ActionColour.Settings);

    private readonly SettingsFonts _fonts;
    private readonly Action<ListingItem?> _pick;
    private readonly Func<string, IAssetProvider<TextureAsset>?>? _icon;
    private readonly Func<string, bool> _within;
    private readonly Func<bool> _tall;

    // no icon = a page under the one above it
    public SettingsNavTemplate(SettingsFonts fonts, Action<ListingItem?> pick, Func<string, IAssetProvider<TextureAsset>?>? icon, Func<string, bool> within, Func<bool> tall)
    {
        _fonts = fonts;
        _pick = pick;
        _icon = icon;
        _within = within;
        _tall = tall;
    }

    public override float Height => _icon == null ? 32f : _tall() ? 38f : 36f;
    public override bool UsesRowBackground => false;
    public override void ConfigureRow(Slot row, ListingStyle style) { }

    public override ListingRow Build(ListingView view, UIBuilder builder, Slot row)
    {
        var line = new Line { Panel = SettingsUI.Panel(row, color.Transparent, color.Transparent, Radius), Template = this };
        if (_icon != null)
        {
            var middle = new float2(0f, 0.5f);
            line.Glyph = SettingsUI.Child(row, "Glyph", middle, middle, new float2(Inset, -Icon * 0.5f), new float2(Inset + Icon, Icon * 0.5f)).AttachComponent<Image>();
            line.Glyph.PreserveAspect.Value = true;
            line.Glyph.HitTarget.Value = false;
        }
        line.Word = SettingsUI.Label(row, "Word", _fonts.Medium, _icon == null ? DashTheme.FontSmall : 14f, BigPaint.RowWord, TextHorizontalAlignment.Left,
            float2.Zero, float2.One, new float2(WordLeft, 0f), new float2(-Inset, 0f), shrinkToFit: true);
        line.Word.HitTarget.Value = false;
        var button = row.AttachComponent<RoundedButton>();
        button.CornerRadius.Value = Radius;
        button.HoverEntered += _ => line.SetHovered(true);
        button.HoverExited += _ => line.SetHovered(false);
        // the column selects, never navigates. pushing the key onto its own path walks that list into an empty category
        button.Clicked += (_, _) => _pick(line.Item);
        return line;
    }

    private sealed class Line : ListingRow
    {
        public required RoundedPanel Panel;
        public required SettingsNavTemplate Template;
        public Image? Glyph;
        public Text Word = null!;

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
            ListingStyle.SetText(Word, item.Label);
            if (Glyph != null && Template._icon?.Invoke(item.Key) is { } icon && !ReferenceEquals(Glyph.Texture.Target, icon))
                Glyph.Texture.Target = icon;
            Repaint();
        }

        public override void OnSelectionChanged() => Repaint();

        private void Repaint()
        {
            bool within = !Selected && Item != null && Template._within(Item.Key);
            SettingsUI.SetPaint(Panel, Selected ? BigPaint.On(Hue, _hovered) : _hovered ? DashTheme.Surface : color.Transparent,
                Selected ? BigPaint.OnRim(Hue) : color.Transparent);
            if (Glyph != null)
                SettingsUI.SetTint(Glyph, Selected || within ? Hue : _hovered ? BigPaint.RowWord : BigPaint.RowGlyph);
            ListingStyle.SetTextColor(Word, Selected || within || _hovered ? DashTheme.Text : Glyph == null ? DashTheme.TextDim : BigPaint.RowWord);
        }
    }
}
