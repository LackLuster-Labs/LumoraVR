// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Helio.UI;
using Helio.UI.Layout;
using Helio.UI.Listing;
using Lumora.Core.Localization;
using Lumora.Core.Math;

namespace Lumora.Core.Components.UI;

// in a row its as wide as its word so no language needs a width of its own
internal sealed class QuickButton
{
    public const float Height = 32f;
    public const float WideHeight = 38f;
    private const float Inset = 12f;

    public enum Look
    {
        Plain,
        Quiet,
        Accent,
        Danger,
        Soft,
    }

    public readonly Slot Slot;
    public readonly RoundedButton Button;
    private readonly RoundedPanel _plate;
    private readonly Image? _glyph;
    private readonly Text? _word;
    private Look _look;
    private color _hue;
    private color? _ink;
    private bool _hovered;
    private bool _available = true;

    public string Word => _word?.Content.Value ?? string.Empty;
    public bool Available => _available;

    private QuickButton(Slot slot, RoundedButton button, RoundedPanel plate, Image? glyph, Text? word, Look look, in color hue, color? ink)
    {
        Slot = slot;
        Button = button;
        _plate = plate;
        _glyph = glyph;
        _word = word;
        _look = look;
        _hue = hue;
        _ink = ink;
    }

    // no word makes it a square, a width fixes it and the word shrinks to fit
    // ink only tints the glyph, the word keeps the looks colour
    public static QuickButton InRow(Dashboard dash, Slot row, string name, string? icon, in LocaleText label, Look look, Action press,
        float glyph = 15f, color? ink = null, float width = 0f, color? hue = null)
    {
        var slot = row.AddSlot(name);
        slot.AttachComponent<RectTransform>();
        slot.AttachComponent<DrawBatchRoot>();
        bool worded = !label.IsEmpty;
        bool sized = !worded || width > 0f;
        if (sized)
        {
            var size = slot.AttachComponent<LayoutElement>();
            size.MinHeight.Value = Height;
            size.PreferredHeight.Value = Height;
            size.MinWidth.Value = width > 0f ? width : Height;
            size.PreferredWidth.Value = width > 0f ? width : Height;
        }
        var plate = SettingsUI.Panel(slot, DashTheme.Surface, BigPaint.CardRim, DashTheme.RadiusControl);
        Image? image = null;
        Text? word = null;
        if (worded && width > 0f)
        {
            var column = QuickCentre.Column(slot, "Lines", 0f, 4f, 4f);
            word = QuickCentre.Shrink(QuickCentre.Word(column, "Word", dash.FontSemibold.Target ?? dash.Font.Target, DashTheme.FontSmall, DashTheme.Text));
        }
        else
        {
            var lay = slot.AttachComponent<HorizontalLayout>();
            lay.PaddingLeft.Value = worded ? Inset : 0f;
            lay.PaddingRight.Value = worded ? Inset : 0f;
            lay.StretchWidth.Value = false;
            lay.StretchHeight.Value = false;
            lay.MainAlignment.Value = MainAxisAlignment.Center;
            lay.CrossAlignment.Value = LayoutAlignment.Center;
            image = icon == null ? null : QuickCentre.Glyph(slot, dash, "Glyph", icon, glyph, DashTheme.Text);
            if (worded)
            {
                // a spacer holds the height up, a size on the button itself would count for its width too
                // and leave no bloody room for the word - xlinka
                QuickCentre.Box(slot, "Gap", icon == null ? 1f : 7f, Height);
                word = QuickCentre.Word(slot, "Word", dash.FontSemibold.Target ?? dash.Font.Target, DashTheme.FontSmall, DashTheme.Text);
            }
        }
        return Finish(slot, plate, image, word, label, look, hue ?? DashTheme.Text, ink, press);
    }

    public static QuickButton Wide(Dashboard dash, Slot host, string icon, in color hue, in LocaleText label, Action press)
    {
        host.AttachComponent<DrawBatchRoot>();
        var plate = SettingsUI.Panel(host, DashTheme.Surface, BigPaint.CardRim, DashTheme.RadiusControl);
        var glyph = SettingsUI.Child(host, "Glyph", new float2(0f, 0.5f), new float2(0f, 0.5f), new float2(Inset, -8f), new float2(Inset + 16f, 8f));
        var image = glyph.AttachComponent<Image>();
        image.Texture.Target = dash.IconProvider(icon);
        image.PreserveAspect.Value = true;
        image.HitTarget.Value = false;
        var word = SettingsUI.Label(host, "Word", dash.FontSemibold.Target ?? dash.Font.Target, DashTheme.FontSmall, DashTheme.Text,
            TextHorizontalAlignment.Left, float2.Zero, float2.One, new float2(Inset + 26f, 0f), new float2(-8f, 0f)).Shrinks();
        word.HitTarget.Value = false;
        return Finish(host, plate, image, word, label, Look.Plain, DashTheme.Text, hue, press);
    }

    private static QuickButton Finish(Slot slot, RoundedPanel plate, Image? image, Text? word, in LocaleText label, Look look, in color hue,
        color? ink, Action press)
    {
        if (word != null)
            LocaleTextRegistry.Bind(word, label);
        var button = slot.AttachComponent<RoundedButton>();
        button.CornerRadius.Value = DashTheme.RadiusControl;
        button.Clicked += (_, _) => press();
        var made = new QuickButton(slot, button, plate, image, word, look, hue, ink);
        button.HoverEntered += _ => { made._hovered = true; made.Paint(); };
        button.HoverExited += _ => { made._hovered = false; made.Paint(); };
        made.Paint();
        return made;
    }

    public void SetText(string text)
    {
        if (_word != null)
            ListingStyle.SetText(_word, text);
    }

    public void SetTip(string tip)
    {
        if (Button.Tip.Value != tip)
            Button.Tip.Value = tip;
    }

    public void SetHue(in color hue)
    {
        if (_hue.Equals(hue))
            return;
        _hue = hue;
        Paint();
    }

    public void SetLook(Look look)
    {
        if (_look == look)
            return;
        _look = look;
        Paint();
    }

    public void SetShown(bool shown) => ListingStyle.SetActive(Slot, shown);

    public void SetAvailable(bool available)
    {
        if (_available == available)
            return;
        _available = available;
        ListingStyle.SetInteractable(Button, available);
        if (!available)
            _hovered = false;
        Paint();
    }

    private void Paint()
    {
        if (_plate.IsDestroyed)
            return;
        var (fill, rim, ink) = _look switch
        {
            Look.Accent => (BigPaint.Main(DashTheme.Accent, _hovered), DashTheme.Accent, DashTheme.Text),
            Look.Danger => (_hovered ? BigPaint.Soft(DashTheme.Negative) : DashTheme.Surface,
                BigPaint.Mix(DashTheme.Panel, DashTheme.Negative, _hovered ? 0.6f : 0.35f), DashTheme.NegativeHover),
            Look.Soft => (BigPaint.Soft(_hue, _hovered), BigPaint.SoftRim(_hue, _hovered), _hue),
            Look.Quiet => (_hovered ? DashTheme.SurfaceHover : DashTheme.Surface, BigPaint.CardRim, _hovered ? DashTheme.Text : DashTheme.TextDim),
            _ => (_hovered ? DashTheme.SurfaceHover : DashTheme.Surface, BigPaint.CardRim, DashTheme.Text),
        };
        if (!_available)
            (fill, rim, ink) = (BigPaint.Card, BigPaint.CardRim, DashTheme.TextMuted);
        SettingsUI.SetPaint(_plate, fill, rim);
        if (_glyph != null)
            SettingsUI.SetTint(_glyph, _available ? _ink ?? ink : ink);
        if (_word != null)
            ListingStyle.SetTextColor(_word, ink);
    }
}
