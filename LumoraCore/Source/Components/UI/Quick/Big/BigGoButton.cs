// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Helio.UI;
using Helio.UI.Listing;
using Lumora.Core.Math;

namespace Lumora.Core.Components.UI;

internal sealed class BigGoButton
{
    public const float Height = 72f;
    private const float Icon = 24f;
    private const float Left = 18f;
    private const float CancelWidth = 88f;
    private const float CancelHeight = 32f;
    private const float Bar = 4f;

    public readonly Slot Slot;
    public readonly RoundedButton Button;
    private readonly RoundedPanel _plate;
    private readonly Image _glyph;
    private readonly Text _word;
    private readonly Text _note;
    private readonly RectTransform _lines;
    private readonly Slot _track;
    private readonly RectTransform _fill;
    private readonly BigAction _cancel;
    private readonly color _hue;
    private readonly Dashboard _dash;
    private string _icon;
    private bool _hovered;
    private bool _available = true;
    private bool _cancels;

    public string WordShown => _word.Content.Value;
    public string NoteShown => _note.Content.Value;
    public bool Available => _available;
    public bool Cancels => _cancels;
    public Slot CancelSlot => _cancel.Slot;
    public float ProgressShown => _track.ActiveSelf.Value ? _fill.AnchorMax.Value.x : -1f;

    public BigGoButton(Dashboard dash, Slot host, string icon, in color hue, Action press, Action cancel)
    {
        Slot = host;
        _hue = hue;
        _dash = dash;
        _icon = icon;
        host.AttachComponent<DrawBatchRoot>();
        _plate = SettingsUI.Panel(host, color.Transparent, color.Transparent, DashTheme.RadiusCard);
        var glyph = SettingsUI.Child(host, "Glyph", new float2(0f, 0.5f), new float2(0f, 0.5f), new float2(Left, -Icon * 0.5f), new float2(Left + Icon, Icon * 0.5f));
        _glyph = glyph.AttachComponent<Image>();
        _glyph.Texture.Target = dash.IconProvider(icon);
        _glyph.PreserveAspect.Value = true;
        _glyph.HitTarget.Value = false;
        var lines = QuickCentre.Column(host, "Lines", 3f, Left + Icon + 14f, 14f);
        _lines = SettingsUI.Rect(lines);
        _word = QuickCentre.Word(lines, "Word", dash.FontBold.Target ?? dash.FontSemibold.Target ?? dash.Font.Target, 18f, DashTheme.Text, TextHorizontalAlignment.Left);
        _note = QuickCentre.Word(lines, "Note", dash.Font.Target, 12.5f, DashTheme.TextDim, TextHorizontalAlignment.Left);
        _note.WordWrap.Value = true;

        _track = SettingsUI.Child(host, "Track", float2.Zero, new float2(1f, 0f), new float2(Left, 7f), new float2(-14f, 7f + Bar));
        SettingsUI.Panel(_track, DashTheme.Field, color.Transparent, Bar * 0.5f);
        var fill = SettingsUI.Child(_track, "Fill", float2.Zero, new float2(0f, 1f), float2.Zero, float2.Zero);
        _fill = SettingsUI.Rect(fill);
        SettingsUI.Panel(fill, hue, color.Transparent, Bar * 0.5f);
        _track.ActiveSelf.Value = false;

        Button = host.AttachComponent<RoundedButton>();
        Button.CornerRadius.Value = DashTheme.RadiusCard;
        Button.Clicked += (_, _) => press();
        Button.HoverEntered += _ => { _hovered = true; Paint(); };
        Button.HoverExited += _ => { _hovered = false; Paint(); };

        var cancelSlot = SettingsUI.Child(host, "Cancel", new float2(1f, 0.5f), new float2(1f, 0.5f),
            new float2(-(CancelWidth + 12f), -CancelHeight * 0.5f), new float2(-12f, CancelHeight * 0.5f));
        _cancel = new BigAction(dash, cancelSlot, string.Empty, QuickWorldLocale.Cancel, DashTheme.TextDim, BigAction.Look.Plain, cancel, centred: true);
        cancelSlot.ActiveSelf.Value = false;
        Paint();
    }

    public void SetIcon(string icon)
    {
        if (_icon == icon)
            return;
        _icon = icon;
        _glyph.Texture.Target = _dash.IconProvider(icon);
    }

    // progress below 0 hides the bar
    public void Set(string word, string note, bool available, bool warning = false, bool cancels = false, float progress = -1f)
    {
        ListingStyle.SetText(_word, word);
        ListingStyle.SetText(_note, note);
        ListingStyle.SetActive(_note.Slot, note.Length > 0);
        ListingStyle.SetTextColor(_note, warning ? DashTheme.Warning : DashTheme.TextDim);
        bool shown = progress >= 0f;
        ListingStyle.SetActive(_track, shown);
        if (shown)
            SettingsUI.SetAnchors(_fill, float2.Zero, new float2(System.Math.Clamp(progress, 0.02f, 1f), 1f));
        if (_cancels != cancels)
        {
            _cancels = cancels;
            ListingStyle.SetActive(_cancel.Slot, cancels);
            SettingsUI.SetOffsets(_lines, new float2(Left + Icon + 14f, 0f), new float2(cancels ? -(CancelWidth + 24f) : -14f, 0f));
        }
        if (_available != available)
        {
            _available = available;
            ListingStyle.SetInteractable(Button, available);
            if (!available)
                _hovered = false;
        }
        Paint();
    }

    private void Paint()
    {
        if (_plate.IsDestroyed)
            return;
        bool live = _available || _cancels;
        SettingsUI.SetPaint(_plate, live ? BigPaint.Mix(DashTheme.Panel, _hue, _hovered ? 0.42f : 0.34f) : BigPaint.Card,
            live ? BigPaint.Mix(DashTheme.Panel, _hue, 0.85f) : BigPaint.CardRim);
        SettingsUI.SetTint(_glyph, live ? DashTheme.Text : DashTheme.TextMuted);
        ListingStyle.SetTextColor(_word, live ? DashTheme.Text : DashTheme.TextDim);
    }
}
