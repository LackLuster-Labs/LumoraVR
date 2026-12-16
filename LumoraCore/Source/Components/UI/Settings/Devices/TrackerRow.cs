// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Helio.UI;
using Helio.UI.Listing;
using Lumora.Core.Assets;
using Lumora.Core.Components.Avatar;
using Lumora.Core.Input;
using Lumora.Core.Input.Worn;
using Lumora.Core.Localization;
using Lumora.Core.Math;

namespace Lumora.Core.Components.UI;

internal sealed class TrackerRow
{
    private const float Closed = 56f;
    private const float Pad = 10f;
    private const float Inset = 14f;
    private const float Gap = 12f;
    private const float WordsLeft = Inset + WornDot.Size + Gap;
    private const float PlaceWidth = 134f;
    private const float PlaceHeight = 30f;
    private const float Arrow = 12f;
    private const float Control = SettingsMetrics.ControlHeight;
    private const float ForgetWidth = 96f;
    // below this the place and the battery go under the name
    private const float OneLine = 470f;
    private const float SecondLine = PlaceHeight + 12f;
    private const float Inside = Control + 10f + Control + 14f;

    private readonly SettingsFonts _fonts;
    private readonly SettingsRowFit _fit;
    private readonly SettingsScreen _screen;
    private readonly CardRow _card;
    private readonly WornDot _dot;
    private readonly Text _name, _line;
    private readonly SettingsDropButton _place;
    private readonly BatteryGauge _battery;
    private readonly Slot _batterySlot;
    private readonly Image _arrow;
    private readonly Slot _inside;
    private readonly TextInput _field;
    private readonly ToggleSwitch _switch;
    private readonly Slot _switchSlot;
    private readonly Text _switchWord, _calibrated;
    private readonly SettingsChip _forget;
    private readonly IAssetProvider<TextureAsset>? _shut, _opened;

    private WornDevice? _device;
    private int _version = -1, _measures = -1;
    private string? _language;
    private bool _lit, _open;
    private bool _sure;
    private string _note = string.Empty;
    private float _width;
    private string? _editing;

    public Slot Slot { get; }
    public string Key => _device?.Key ?? string.Empty;

    public Action<string, bool>? Pointed;

    public TrackerRow(Slot host, SettingsFonts fonts, SettingsRowFit fit, SettingsScreen screen, Func<string, IAssetProvider<TextureAsset>?> icons)
    {
        Slot = host;
        _fonts = fonts;
        _fit = fit;
        _screen = screen;
        _shut = icons("forward");
        _opened = icons("chevron-down");
        _card = SettingsUI.Card(host);
        var press = host.AttachComponent<Button>();
        press.HoverEntered += _ => Pointed?.Invoke(Key, true);
        press.HoverExited += _ => Pointed?.Invoke(Key, false);
        press.Clicked += (_, _) => _screen.OpenTracker(Key);

        var corner = new float2(0f, 1f);
        _dot = new WornDot(SettingsUI.Child(host, "Dot", corner, corner, float2.Zero, float2.Zero), fonts.Strong);
        _name = SettingsUI.Label(host, "Name", fonts.Medium, SettingsMetrics.LabelSize, DashTheme.Text, TextHorizontalAlignment.Left, corner, corner, float2.Zero, float2.Zero);
        _line = SettingsUI.Label(host, "Line", fonts.Body, SettingsMetrics.HintSize, BigPaint.RowGlyph, TextHorizontalAlignment.Left, corner, corner, float2.Zero, float2.Zero);
        foreach (var text in new[] { _name, _line })
        {
            text.WordWrap.Value = true;
            text.HitTarget.Value = false;
        }

        var place = SettingsUI.Child(host, "Place", corner, corner, float2.Zero, float2.Zero);
        _place = SettingsDropButton.Build(place, fonts.Medium, () => _screen.PickPlace(Slot, Key));
        _batterySlot = SettingsUI.Child(host, "Battery", corner, corner, float2.Zero, float2.Zero);
        _battery = new BatteryGauge(_batterySlot, fonts.Medium);
        _arrow = SettingsUI.Child(host, "Arrow", corner, corner, float2.Zero, float2.Zero).AttachComponent<Image>();
        _arrow.PreserveAspect.Value = true;
        _arrow.HitTarget.Value = false;

        _inside = SettingsUI.Child(host, "Inside", corner, corner, float2.Zero, float2.Zero);
        _field = SettingsTextFieldTemplate.Field(SettingsUI.Child(_inside, "Field", corner, corner, float2.Zero, float2.Zero), fonts);
        _field.SubmitOnBlur.Value = true;
        _field.MaxLength.Value = 32;
        _field.EditingStarted += _ => _editing = Key;
        _field.EditingFinished += (_, text) =>
        {
            if (_editing != null)
                _screen.RenameTracker(_editing, text);
            _editing = null;
        };
        _switchSlot = SettingsUI.Child(_inside, "Switch", corner, corner, float2.Zero, float2.Zero);
        _switchSlot.AttachComponent<Button>().Clicked += (_, _) => _screen.SwitchTracker(Key, _device is { SwitchedOff: true });
        _switch = ToggleSwitch.Build(_switchSlot, fonts.Body, worded: false);
        _switchWord = SettingsUI.Label(_inside, "Use", fonts.Medium, DashTheme.FontSmall, BigPaint.RowWord, TextHorizontalAlignment.Right, corner, corner, float2.Zero, float2.Zero, shrinkToFit: true);
        _calibrated = SettingsUI.Label(_inside, "Calibrated", fonts.Body, SettingsMetrics.HintSize, BigPaint.RowGlyph, TextHorizontalAlignment.Left, corner, corner, float2.Zero, float2.Zero, shrinkToFit: true);
        _switchWord.HitTarget.Value = false;
        _calibrated.HitTarget.Value = false;
        _forget = SettingsChip.Build(SettingsUI.Child(_inside, "Forget", corner, corner, float2.Zero, float2.Zero), fonts.Medium, DashTheme.FontSmall, SettingsMetrics.ControlRadius);
        _forget.Button.Clicked += (_, _) => _screen.ForgetTracker(Key);
    }

    private static bool Narrow(float width) => width < OneLine;

    private static string LineOf(WornDevice device, string note)
        => note.Length > 0 ? note : WornWords.Trouble(device) is { Length: > 0 } trouble ? trouble : WornWords.Line(device);

    private static SettingsRowWords Measure(SettingsRowFit fit, SettingsFonts fonts, WornDevice device, string note, float width)
        => fit.Words(fonts, device.Name, LineOf(device, note), WordsRight(width) - WordsLeft);

    private static float WordsRight(float width)
        => width - Inset - Arrow - Gap - (Narrow(width) ? 0f : BatteryGauge.Width + Gap + PlaceWidth + Gap);

    private static float TopOf(in SettingsRowWords words) => MathF.Max(Closed, words.Height + Pad * 2f);

    public static float HeightFor(SettingsRowFit fit, SettingsFonts fonts, WornDevice device, string note, float width, bool open)
        => TopOf(Measure(fit, fonts, device, note, width)) + (Narrow(width) ? SecondLine : 0f) + (open ? Inside : 0f);

    public void Edges(bool top, bool bottom) => _card.SetEdges(top, bottom, !top);

    // note replaces the state line, its the result of the last move
    public void Show(WornDevice device, float width, bool open, bool lit, bool sure, string note)
    {
        string language = LocaleManager.CurrentLocale;
        if (ReferenceEquals(_device, device) && _version == device.Version && ReferenceEquals(_language, language)
            && _lit == lit && _open == open && _sure == sure && _width == width && _note == note && _measures == _fit.Measures)
            return;
        if (!ReferenceEquals(_device, device) && _field.IsFocused)
            _field.Cancel();
        _device = device;
        _version = device.Version;
        _language = language;
        _lit = lit;
        _open = open;
        _sure = sure;
        _note = note;
        _width = width;
        _measures = _fit.Measures;
        Arrange(Measure(_fit, _fonts, device, note, width), width, open);

        var hue = WornColours.Of(device);
        _dot.Show(WornWords.Mark(device), hue, BodyMap.Shows(device), lit);
        ListingStyle.SetText(_name, device.Name);
        ListingStyle.SetTextColor(_name, device.SwitchedOff ? DashTheme.TextDim : DashTheme.Text);
        ListingStyle.SetText(_line, LineOf(device, note));
        ListingStyle.SetTextColor(_line, note.Length == 0 && device.NeedsCalibration && !device.SwitchedOff ? DashTheme.Warning
            : note.Length > 0 ? DashTheme.Text : BigPaint.RowGlyph);
        _place.Show(WornWords.Place(device.Place), true);
        _battery.Show(device.Battery, silent: device.State == WornState.Off);
        var arrow = open ? _opened : _shut;
        if (arrow != null && !ReferenceEquals(_arrow.Texture.Target, arrow))
            _arrow.Texture.Target = arrow;
        SettingsUI.SetTint(_arrow, open ? DashTheme.Text : DashTheme.TextDim);
        SettingsUI.SetCard(_card, lit ? BigPaint.On(hue) : BigPaint.Card, BigPaint.CardRim);
        ListingStyle.SetActive(_inside, open);
        if (!open)
            return;

        string own = "Settings.Devices.Tracker.Name".AsLocale("Name it, like {0}", device.Model).Resolve();
        if (_field.Placeholder.Value != own)
            _field.Placeholder.Value = own;
        if (!_field.IsFocused && _field.Text.Value != device.GivenName)
            _field.Text.Value = device.GivenName;
        _switch.SetValue(!device.SwitchedOff, true);
        ListingStyle.SetText(_switchWord, "Settings.Devices.Tracker.Use".AsLocale("Use it").Resolve());
        ListingStyle.SetText(_calibrated, WornWords.Calibrated(device.CalibratedAt));
        ListingStyle.SetText(_forget.Text, (sure ? "Settings.Devices.Tracker.ForgetSure".AsLocale("Really?") : "Settings.Devices.Tracker.Forget".AsLocale("Forget it")).Resolve());
        _forget.SetPaint(sure ? BigPaint.Soft(DashTheme.Negative) : DashTheme.SurfaceHover, sure ? BigPaint.Soft(DashTheme.Negative, true) : DashTheme.SurfacePressed,
            sure ? BigPaint.SoftRim(DashTheme.Negative) : BigPaint.CardRim, sure ? DashTheme.Negative : DashTheme.Text);
    }

    private void Arrange(in SettingsRowWords words, float width, bool open)
    {
        bool narrow = Narrow(width);
        float tall = TopOf(words), right = width - Inset - Arrow;
        SettingsUI.Place(_dot.Slot, Inset, (tall - WornDot.Size) * 0.5f, WornDot.Size, WornDot.Size);
        SettingsUI.Place(_arrow.Slot, right, (tall - Arrow) * 0.5f, Arrow, Arrow);
        float gauge = narrow ? width - Inset - BatteryGauge.Width : right - Gap - BatteryGauge.Width;
        SettingsUI.Place(_batterySlot, gauge, narrow ? tall - 5f : (tall - 36f) * 0.5f, BatteryGauge.Width, 36f);
        if (narrow)
            SettingsUI.Place(_place.Slot, WordsLeft, tall - 2f, gauge - Gap - WordsLeft, PlaceHeight);
        else
            SettingsUI.Place(_place.Slot, gauge - Gap - PlaceWidth, (tall - PlaceHeight) * 0.5f, PlaceWidth, PlaceHeight);
        float top = (tall - words.Height) * 0.5f, wide = WordsRight(width) - WordsLeft;
        SettingsUI.Place(_name.Slot, WordsLeft, top, wide, words.Label);
        SettingsUI.Place(_line.Slot, WordsLeft, top + words.Height - words.Hint, wide, words.Hint);
        if (!open)
            return;
        float inner = width - WordsLeft - Inset;
        SettingsUI.Place(_inside, WordsLeft, tall + (narrow ? SecondLine : 0f), inner, Inside);
        float word = MathF.Min(150f, inner * 0.34f);
        float switchLeft = inner - ToggleSwitch.TrackWidth;
        SettingsUI.Place(_switchSlot, switchLeft, 0f, ToggleSwitch.TrackWidth, Control);
        SettingsUI.Place(_switchWord.Slot, switchLeft - 10f - word, 0f, word, Control);
        SettingsUI.Place(_field.Slot, 0f, 0f, switchLeft - 10f - word - Gap, Control);
        float forget = MathF.Min(ForgetWidth, inner * 0.45f);
        SettingsUI.Place(_calibrated.Slot, 2f, Control + 10f, inner - forget - Gap, Control);
        SettingsUI.Place(_forget.Slot, inner - forget, Control + 10f, forget, Control);
    }

    public void Drop()
    {
        if (_field.IsFocused)
            _field.Cancel();
        _editing = null;
        _device = null;
    }
}
