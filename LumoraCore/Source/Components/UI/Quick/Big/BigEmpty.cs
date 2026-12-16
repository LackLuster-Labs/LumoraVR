// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Helio.UI;
using Helio.UI.Listing;
using Lumora.Core.Localization;
using Lumora.Core.Math;

namespace Lumora.Core.Components.UI;

internal sealed class BigEmpty
{
    private const float Tile = 48f;
    private const float Glyph = 22f;

    public readonly Slot Slot;
    private readonly Dashboard _dash;
    private readonly Image _glyph;
    private readonly Text _words;
    private readonly BigAction _button;
    private Action? _press;

    public string Words => Slot.ActiveSelf.Value ? _words.Content.Value : string.Empty;
    public Slot ButtonSlot => _button.Slot;

    public BigEmpty(Dashboard dash, Slot host, in color hue)
    {
        _dash = dash;
        Slot = SettingsUI.Fill(host, "Empty");
        var middle = new float2(0.5f, 0.5f);
        var tile = SettingsUI.Child(Slot, "Tile", middle, middle, new float2(-Tile * 0.5f, 34f), new float2(Tile * 0.5f, 34f + Tile));
        SettingsUI.Panel(tile, BigPaint.Soft(hue), color.Transparent, DashTheme.RadiusCard);
        _glyph = SettingsUI.Child(tile, "Glyph", middle, middle, new float2(-Glyph * 0.5f, -Glyph * 0.5f), new float2(Glyph * 0.5f, Glyph * 0.5f)).AttachComponent<Image>();
        _glyph.PreserveAspect.Value = true;
        _glyph.HitTarget.Value = false;
        _glyph.Tint.Value = hue;
        _words = SettingsUI.Label(Slot, "Text", dash.Font.Target, DashTheme.FontBody, DashTheme.TextDim, TextHorizontalAlignment.Center,
            new float2(0f, 0.5f), new float2(1f, 0.5f), new float2(40f, -24f), new float2(-40f, 18f));
        _words.WordWrap.Value = true;
        _words.VerticalAlignment.Value = TextVerticalAlignment.Top;
        _words.HitTarget.Value = false;
        var press = SettingsUI.Child(Slot, "Button", middle, middle, new float2(-100f, -72f), new float2(100f, -34f));
        _button = new BigAction(dash, press, string.Empty, QuickLocale.SignIn, hue, BigAction.Look.Main, () => _press?.Invoke(), centred: true);
        Slot.ActiveSelf.Value = false;
    }

    public void Say(in LocaleText words, string icon, LocaleText? button = null, Action? press = null)
    {
        LocaleTextRegistry.Bind(_words, words);
        var texture = _dash.IconProvider(icon);
        if (!ReferenceEquals(_glyph.Texture.Target, texture))
            _glyph.Texture.Target = texture;
        ListingStyle.SetActive(_button.Slot, button != null);
        if (button is { } label)
            _button.Set(label);
        _press = press;
    }
}
