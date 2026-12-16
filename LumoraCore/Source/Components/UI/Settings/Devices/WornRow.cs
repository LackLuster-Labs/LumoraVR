// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Helio.UI;
using Helio.UI.Listing;
using Lumora.Core.Assets;
using Lumora.Core.Input.Worn;
using Lumora.Core.Math;

namespace Lumora.Core.Components.UI;

internal sealed class WornRow
{
    private const float Height = 56f;
    private const float Pad = 10f;
    private const float Inset = 14f;
    private const float Gap = 12f;
    private const float WordsLeft = Inset + WornDot.Size + Gap;

    private readonly CardRow _card;
    private readonly WornDot _dot;
    private readonly Image _glyph;
    private readonly Text _name;
    private readonly Text _line;
    private readonly RectTransform _nameRect, _lineRect;
    private readonly SettingsRowFit _fit;
    private readonly SettingsFonts _fonts;
    private readonly BatteryGauge _battery;
    private readonly Func<string, IAssetProvider<TextureAsset>?> _icons;
    private WornDevice? _device;
    private int _version = -1, _measures = -1;
    private string? _language;
    private bool _lit;
    private float _width;

    public Slot Slot { get; }
    public string Key => _device?.Key ?? string.Empty;

    public Action<string, bool>? Pointed;
    public Action<string>? Pressed;

    public WornRow(Slot host, SettingsFonts fonts, SettingsRowFit fit, Func<string, IAssetProvider<TextureAsset>?> icons)
    {
        Slot = host;
        _fonts = fonts;
        _fit = fit;
        _icons = icons;
        _card = SettingsUI.Card(host);
        var middle = new float2(0f, 0.5f);
        _dot = new WornDot(SettingsUI.Child(host, "Dot", middle, middle, new float2(Inset, -WornDot.Size * 0.5f), new float2(Inset + WornDot.Size, WornDot.Size * 0.5f)), fonts.Strong);
        _glyph = SettingsUI.Child(host, "Glyph", middle, middle, new float2(Inset + 1f, -11f), new float2(Inset + 23f, 11f)).AttachComponent<Image>();
        _glyph.PreserveAspect.Value = true;
        _glyph.HitTarget.Value = false;
        _name = Words("Name", fonts.Medium, SettingsMetrics.LabelSize, DashTheme.Text);
        _line = Words("Line", fonts.Body, SettingsMetrics.HintSize, BigPaint.RowGlyph);
        _nameRect = SettingsUI.Rect(_name.Slot);
        _lineRect = SettingsUI.Rect(_line.Slot);
        var right = new float2(1f, 0.5f);
        _battery = new BatteryGauge(SettingsUI.Child(host, "Battery", right, right,
            new float2(-(Inset + BatteryGauge.Width), -18f), new float2(-Inset, 18f)), fonts.Medium);
        var button = host.AttachComponent<Button>();
        button.HoverEntered += _ => Pointed?.Invoke(Key, true);
        button.HoverExited += _ => Pointed?.Invoke(Key, false);
        button.Clicked += (_, _) => Pressed?.Invoke(Key);
    }

    private Text Words(string name, IAssetProvider<FontSet>? font, float size, in color tint)
    {
        var middle = new float2(0f, 0.5f);
        var text = SettingsUI.Label(Slot, name, font, size, tint, TextHorizontalAlignment.Left, middle, middle, float2.Zero, float2.Zero);
        text.WordWrap.Value = true;
        text.HitTarget.Value = false;
        return text;
    }

    private static SettingsRowWords Measure(SettingsRowFit fit, SettingsFonts fonts, WornDevice device, float width)
        => fit.Words(fonts, WornWords.TitleOnYou(device), WornWords.LineOnYou(device), width - WordsLeft - Inset - BatteryGauge.Width - Gap);

    public static float HeightFor(SettingsRowFit fit, SettingsFonts fonts, WornDevice device, float width)
        => MathF.Max(Height, Measure(fit, fonts, device, width).Height + Pad * 2f);

    public void Edges(bool top, bool bottom) => _card.SetEdges(top, bottom, !top);

    public void Show(WornDevice device, float width, bool lit)
    {
        string language = Localization.LocaleManager.CurrentLocale;
        if (ReferenceEquals(_device, device) && _version == device.Version && ReferenceEquals(_language, language) && _lit == lit && _width == width && _measures == _fit.Measures)
            return;
        _width = width;
        _measures = _fit.Measures;
        _device = device;
        _version = device.Version;
        _language = language;
        _lit = lit;

        bool gear = device.Kind is WornKind.Gamepad or WornKind.Vehicle;
        ListingStyle.SetActive(_dot.Slot, !gear);
        ListingStyle.SetActive(_glyph.Slot, gear);
        bool used = device.Kind != WornKind.Tracker || BodyMap.Shows(device);
        if (gear)
        {
            var icon = _icons(device.Kind == WornKind.Gamepad ? "gamepad" : "flight-stick");
            if (icon != null && !ReferenceEquals(_glyph.Texture.Target, icon))
                _glyph.Texture.Target = icon;
            SettingsUI.SetTint(_glyph, WornColours.Of(device));
        }
        else
        {
            _dot.Show(WornWords.Mark(device), WornColours.Of(device), used, lit);
        }

        ListingStyle.SetText(_name, WornWords.TitleOnYou(device));
        ListingStyle.SetText(_line, WornWords.LineOnYou(device));
        var words = Measure(_fit, _fonts, device, width);
        float left = WordsLeft, right = width - Inset - BatteryGauge.Width - Gap, half = words.Height * 0.5f;
        SettingsUI.SetOffsets(_nameRect, new float2(left, half - words.Label), new float2(right, half));
        SettingsUI.SetOffsets(_lineRect, new float2(left, -half), new float2(right, words.Hint - half));
        ListingStyle.SetTextColor(_line, device.NeedsCalibration && !device.SwitchedOff ? DashTheme.Warning : BigPaint.RowGlyph);
        _battery.Show(device.Battery, silent: device.State == WornState.Off);
        SettingsUI.SetCard(_card, lit ? BigPaint.On(WornColours.Of(device)) : BigPaint.Card, BigPaint.CardRim);
    }
}
