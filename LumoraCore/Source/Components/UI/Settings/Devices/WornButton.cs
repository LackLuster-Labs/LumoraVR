// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Helio.UI;
using Helio.UI.Listing;
using Lumora.Core.Assets;
using Lumora.Core.Math;

namespace Lumora.Core.Components.UI;

internal sealed class WornButton
{
    private const float Glyph = 16f;
    private const float Gap = 8f;
    private const float Side = 14f;
    private const float Size = 13.5f;

    private readonly RoundedPanel _panel;
    private readonly Image _glyph;
    private readonly Text _word;
    private readonly Button _button;
    private bool _hovered, _able;

    public Slot Slot { get; }

    public WornButton(Slot host, IAssetProvider<FontSet>? font, IAssetProvider<TextureAsset>? icon, Action press)
    {
        Slot = host;
        _panel = SettingsUI.Panel(host, DashTheme.Surface, BigPaint.CardRim, SettingsMetrics.ControlRadius);
        var middle = new float2(0f, 0.5f);
        _glyph = SettingsUI.Child(host, "Glyph", middle, middle, new float2(Side, -Glyph * 0.5f), new float2(Side + Glyph, Glyph * 0.5f)).AttachComponent<Image>();
        _glyph.PreserveAspect.Value = true;
        _glyph.HitTarget.Value = false;
        _glyph.Texture.Target = icon!;
        _word = SettingsUI.Label(host, "Word", font, Size, DashTheme.Text, TextHorizontalAlignment.Left,
            float2.Zero, float2.One, new float2(Side + Glyph + Gap, 0f), new float2(-Side + 2f, 0f), shrinkToFit: true);
        _word.HitTarget.Value = false;
        _button = host.AttachComponent<Button>();
        _button.HoverEntered += _ => Hover(true);
        _button.HoverExited += _ => Hover(false);
        _button.Clicked += (_, _) => press();
    }

    public static float WidthFor(string word, SettingsRowFit fit, SettingsFonts fonts)
        => MathF.Ceiling(Side + Glyph + Gap + fit.MeasureWidth(fonts.Medium, word, Size) + Side);

    private void Hover(bool on)
    {
        _hovered = on;
        Paint();
    }

    public void Show(string word, bool able)
    {
        _able = able;
        ListingStyle.SetText(_word, word);
        ListingStyle.SetInteractable(_button, able);
        Paint();
    }

    private void Paint()
    {
        SettingsUI.SetPaint(_panel, _able ? BigPaint.On(DashTheme.Accent, _hovered) : DashTheme.Surface, _able ? DashTheme.Accent : BigPaint.CardRim);
        ListingStyle.SetTextColor(_word, _able ? DashTheme.Text : DashTheme.TextMuted);
        SettingsUI.SetTint(_glyph, _able ? DashTheme.Text : DashTheme.TextMuted);
    }
}
