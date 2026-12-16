// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Helio.UI;
using Helio.UI.Listing;
using Lumora.Core.Localization;
using Lumora.Core.Math;

namespace Lumora.Core.Components.UI;

internal sealed class BigAction
{
    public const float Height = 38f;
    private const float Icon = 16f;
    private const float Inset = 12f;

    public enum Look
    {
        Plain,
        Main,
        Danger,
    }

    public readonly Slot Slot;
    public readonly RoundedButton Button;
    private readonly Dashboard _dash;
    private readonly RoundedPanel _plate;
    private readonly Image? _glyph;
    private readonly Text _word;
    private readonly color _hue;
    private Look _look;
    private string _icon;
    private bool _hovered;
    private bool _available = true;
    private bool _still;

    public string Word => _word.Content.Value;

    // width estimate on the high side, for rows laid out before any text is measured
    public static float Letters(string word)
    {
        float width = 0f;
        foreach (char c in word)
            width += c switch
            {
                >= (char)0x1100 => 13.2f,
                'm' or 'w' => 10.8f,
                'i' or 'l' or 'j' or '\'' or '.' or ',' or ' ' => 3.4f,
                't' or 'f' or 'r' => 5f,
                's' or 'c' or 'z' => 6f,
                _ => char.IsUpper(c) ? 9f : 7.3f,
            };
        return width;
    }

    // a word that would hang over starts the next line, the 1.04 is room for that
    public static int LinesFor(string words, float size, float width)
        => width <= 1f ? 1 : System.Math.Max(1, (int)MathF.Ceiling(Letters(words) * size / DashTheme.FontSmall * 1.04f / width));

    public static float WidthFor(string word) => MathF.Ceiling(Inset + Icon + 10f + Letters(word) + Inset);
    public bool Available => _available;

    public BigAction(Dashboard dash, Slot host, string icon, in LocaleText word, in color hue, Look look, Action press, bool centred = false)
    {
        Slot = host;
        _dash = dash;
        _hue = hue;
        _look = look;
        _icon = icon;
        host.AttachComponent<DrawBatchRoot>();
        _plate = SettingsUI.Panel(host, DashTheme.Surface, BigPaint.CardRim, DashTheme.RadiusControl);
        var font = dash.FontSemibold.Target ?? dash.Font.Target;
        if (centred)
        {
            var row = QuickCentre.Row(host, "Group", 8f, left: 8f, right: 8f);
            if (icon.Length > 0)
                _glyph = QuickCentre.Glyph(row, dash, "Glyph", icon, Icon - 1f, hue);
            _word = QuickCentre.Word(row, "Word", font, DashTheme.FontSmall, DashTheme.Text);
        }
        else
        {
            var slot = SettingsUI.Child(host, "Glyph", new float2(0f, 0.5f), new float2(0f, 0.5f), new float2(Inset, -Icon * 0.5f), new float2(Inset + Icon, Icon * 0.5f));
            _glyph = slot.AttachComponent<Image>();
            _glyph.Texture.Target = dash.IconProvider(icon);
            _glyph.PreserveAspect.Value = true;
            _glyph.HitTarget.Value = false;
            _word = SettingsUI.Label(host, "Word", font, DashTheme.FontSmall, DashTheme.Text, TextHorizontalAlignment.Left,
                float2.Zero, float2.One, new float2(Inset + Icon + 10f, 0f), new float2(-Inset, 0f), shrinkToFit: true);
            _word.HitTarget.Value = false;
        }
        LocaleTextRegistry.Bind(_word, word);
        Button = host.AttachComponent<RoundedButton>();
        Button.CornerRadius.Value = DashTheme.RadiusControl;
        Button.Clicked += (_, _) => press();
        Button.HoverEntered += _ => { _hovered = true; Paint(); };
        Button.HoverExited += _ => { _hovered = false; Paint(); };
        Paint();
    }

    public void Set(in LocaleText word, string? icon = null, Look? look = null)
    {
        if (_word.Content.Value != word.Resolve())
            LocaleTextRegistry.Bind(_word, word);
        if (icon != null && icon != _icon && _glyph != null)
        {
            _icon = icon;
            _glyph.Texture.Target = _dash.IconProvider(icon);
        }
        if (look is { } other && other != _look)
        {
            _look = other;
            Paint();
        }
    }

    public void SetAvailable(bool available, string tip = "")
    {
        if (Button.Tip.Value != tip)
            Button.Tip.Value = tip;
        if (_available == available)
            return;
        _available = available;
        ListingStyle.SetInteractable(Button, available && !_still);
        if (!available)
            _hovered = false;
        Paint();
    }

    // shows a state and cant be pressed, but keeps its colour
    public void SetStill(bool still)
    {
        if (_still == still)
            return;
        _still = still;
        ListingStyle.SetInteractable(Button, _available && !still);
        if (still)
            _hovered = false;
        Paint();
    }

    private void Paint()
    {
        if (_plate.IsDestroyed)
            return;
        var (fill, rim, ink, glyph) = _look switch
        {
            Look.Main => (BigPaint.Soft(_hue, _hovered), BigPaint.SoftRim(_hue, _hovered), _hue, _hue),
            Look.Danger => (_hovered ? BigPaint.Soft(DashTheme.Negative) : DashTheme.Surface, _hovered ? BigPaint.SoftRim(DashTheme.Negative) : BigPaint.CardRim,
                DashTheme.NegativeHover, DashTheme.NegativeHover),
            _ => (_hovered ? DashTheme.SurfaceHover : DashTheme.Surface, BigPaint.CardRim, DashTheme.Text, _hue),
        };
        if (!_available)
            (fill, rim, ink, glyph) = (DashTheme.Surface, BigPaint.CardRim, DashTheme.TextMuted, DashTheme.TextMuted);
        SettingsUI.SetPaint(_plate, fill, rim);
        ListingStyle.SetTextColor(_word, ink);
        if (_glyph != null)
            SettingsUI.SetTint(_glyph, glyph);
    }
}
