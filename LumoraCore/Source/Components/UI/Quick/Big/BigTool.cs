// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Helio.UI;
using Helio.UI.Listing;
using Lumora.Core.Localization;
using Lumora.Core.Math;

namespace Lumora.Core.Components.UI;

internal sealed class BigTool
{
    public const float Height = 32f;
    private const float Icon = 15f;
    private const float Inset = 11f;

    public readonly Slot Slot;
    private readonly RoundedPanel _plate;
    private readonly RoundedButton _button;
    private readonly Image _glyph;
    private readonly Text _word;
    private readonly color _hue;
    private readonly color? _ink;
    private bool _lit;
    private bool _hovered;
    private bool _tight;

    public string Word => _word.Content.Value;
    public bool Lit => _lit;
    public bool Tight => _tight;

    // ink keeps the glyph in a colour of its own at rest, for a tool that shows a value
    public BigTool(Dashboard dash, Slot parent, string icon, in LocaleText word, in color hue, Action press, color? ink = null)
    {
        _hue = hue;
        _ink = ink;
        Slot = SettingsUI.Child(parent, "Tool", new float2(1f, 1f), new float2(1f, 1f), float2.Zero, float2.Zero);
        Slot.AttachComponent<DrawBatchRoot>();
        _plate = SettingsUI.Panel(Slot, DashTheme.Surface, BigPaint.CardRim, DashTheme.RadiusControl);
        _glyph = SettingsUI.Child(Slot, "Glyph", new float2(0f, 0.5f), new float2(0f, 0.5f), new float2(Inset, -Icon * 0.5f), new float2(Inset + Icon, Icon * 0.5f)).AttachComponent<Image>();
        _glyph.Texture.Target = dash.IconProvider(icon);
        _glyph.PreserveAspect.Value = true;
        _glyph.HitTarget.Value = false;
        _word = SettingsUI.Label(Slot, "Word", dash.FontSemibold.Target ?? dash.Font.Target, DashTheme.FontSmall, DashTheme.Text, TextHorizontalAlignment.Left,
            float2.Zero, float2.One, new float2(Inset + Icon + 8f, 0f), new float2(-4f, 0f));
        _word.HitTarget.Value = false;
        _button = Slot.AttachComponent<RoundedButton>();
        _button.CornerRadius.Value = DashTheme.RadiusControl;
        _button.Clicked += (_, _) => press();
        _button.HoverEntered += _ => { _hovered = true; Paint(); };
        _button.HoverExited += _ => { _hovered = false; Paint(); };
        Set(word);
        Paint();
    }

    public void Set(in LocaleText word)
    {
        LocaleTextRegistry.Bind(_word, word);
        LocaleTextRegistry.Bind(_button.Tip, word);
    }

    public void SetTip(string tip)
    {
        if (_button.Tip.Value != tip)
            _button.Tip.Value = tip;
    }

    public void Light(bool lit)
    {
        if (_lit == lit)
            return;
        _lit = lit;
        Paint();
    }

    public float WidthFor(bool tight) => tight ? Inset * 2f + Icon : MathF.Ceiling(Inset + Icon + 8f + BigAction.Letters(_word.Content.Value) + Inset);

    // right is measured in from the hosts right edge, top down from its top
    public float Place(float right, float top, bool tight)
    {
        _tight = tight;
        ListingStyle.SetActive(_word.Slot, !tight);
        float width = WidthFor(tight);
        SettingsUI.SetOffsets(SettingsUI.Rect(Slot), new float2(-(right + width), -(top + Height)), new float2(-right, -top));
        return width;
    }

    private void Paint()
    {
        if (_plate.IsDestroyed)
            return;
        SettingsUI.SetPaint(_plate, _lit ? BigPaint.On(_hue, _hovered) : _hovered ? DashTheme.SurfaceHover : DashTheme.Surface,
            _lit ? BigPaint.OnRim(_hue) : BigPaint.CardRim);
        SettingsUI.SetTint(_glyph, _lit ? _hue : _ink ?? BigPaint.RowWord);
    }
}
