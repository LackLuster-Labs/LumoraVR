// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Helio.UI;
using Helio.UI.Layout;
using Helio.UI.Listing;
using Lumora.Core.Localization;
using Lumora.Core.Math;

namespace Lumora.Core.Components.UI;

// one line over the foot of the page, at the right where no button sits, and it goes by itself
internal sealed class BigAvatarNotice
{
    public enum Tone
    {
        Busy,
        Good,
        Bad,
    }

    private const float Height = 38f;
    private const float Widest = 560f;
    private const float Seconds = 7f;

    private readonly Slot _slot;
    private readonly RectTransform _rect;
    private readonly Slot _box;
    private readonly RoundedPanel _plate;
    private readonly Image _glyph;
    private readonly Text _text;
    private readonly Slot _track;
    private readonly RectTransform _fill;
    private readonly Dashboard _dash;
    private readonly Button _press;
    private float _left;
    private bool _waits;

    public bool Shown => _slot.ActiveSelf.Value;
    public Slot Box => _press.Slot;
    public string Words => Shown ? _text.Content.Value : string.Empty;
    public Tone ToneShown { get; private set; }

    public BigAvatarNotice(Dashboard dash, Slot host)
    {
        _dash = dash;
        _slot = SettingsUI.Child(host, "Notice", new float2(1f, 0f), new float2(1f, 0f), new float2(-Widest, 0f), new float2(0f, Height));
        _rect = SettingsUI.Rect(_slot);
        _slot.AttachComponent<DrawBatchRoot>().OverlayLevel = 1;
        var side = _slot.AttachComponent<HorizontalLayout>();
        side.MainAlignment.Value = MainAxisAlignment.End;
        side.StretchWidth.Value = false;
        side.StretchHeight.Value = true;
        _box = _slot.AddSlot("Box");
        _box.AttachComponent<RectTransform>();
        _plate = SettingsUI.Panel(_box, DashTheme.Field, BigPaint.CardRim, DashTheme.RadiusControl + 2f);
        _press = _box.AttachComponent<Button>();
        _press.Clicked += (_, _) => { if (!_waits) Hide(); };
        var row = _box.AttachComponent<HorizontalLayout>();
        row.Spacing.Value = 10f;
        row.PaddingLeft.Value = 14f;
        row.PaddingRight.Value = 16f;
        row.StretchWidth.Value = false;
        row.StretchHeight.Value = false;
        row.CrossAlignment.Value = LayoutAlignment.Center;
        _glyph = QuickCentre.Glyph(_box, dash, "Glyph", "avatar", 15f, BigAvatarsPage.Hue);
        _text = QuickCentre.Word(_box, "Text", dash.FontSemibold.Target ?? dash.Font.Target, DashTheme.FontSmall, DashTheme.Text, TextHorizontalAlignment.Left);
        _track = SettingsUI.Child(_box, "Track", float2.Zero, new float2(1f, 0f), new float2(10f, 3f), new float2(-10f, 6f));
        _track.AttachComponent<SkipLayout>();
        SettingsUI.Panel(_track, BigPaint.Rule, color.Transparent, 1.5f);
        var fill = SettingsUI.Child(_track, "Fill", float2.Zero, new float2(0f, 1f), float2.Zero, float2.Zero);
        SettingsUI.Panel(fill, BigAvatarsPage.Hue, color.Transparent, 1.5f);
        _fill = SettingsUI.Rect(fill);
        _slot.ActiveSelf.Value = false;
    }

    // fraction below 0 = no bar
    public void Say(in LocaleText words, Tone tone, float fraction = -1f)
    {
        LocaleTextRegistry.Bind(_text, words);
        ToneShown = tone;
        _waits = tone == Tone.Busy;
        _left = Seconds;
        var ink = tone switch { Tone.Good => DashTheme.Positive, Tone.Bad => DashTheme.Warning, _ => BigAvatarsPage.Hue };
        var icon = _dash.IconProvider(tone switch { Tone.Good => "check", Tone.Bad => "alert", _ => "avatar" });
        if (!ReferenceEquals(_glyph.Texture.Target, icon))
            _glyph.Texture.Target = icon!;
        SettingsUI.SetTint(_glyph, ink);
        SettingsUI.SetPaint(_plate, DashTheme.Field, BigPaint.SoftRim(ink));
        bool bar = fraction >= 0f && tone == Tone.Busy;
        ListingStyle.SetActive(_track, bar);
        if (bar)
            SettingsUI.SetAnchors(_fill, float2.Zero, new float2(System.Math.Clamp(fraction, 0.02f, 1f), 1f));
        ListingStyle.SetActive(_slot, true);
    }

    public void Step(float seconds)
    {
        if (!Shown || _waits)
            return;
        _left -= seconds;
        if (_left <= 0f)
            Hide();
    }

    public void Hide() => ListingStyle.SetActive(_slot, false);

    public void Layout(float width)
    {
        SettingsUI.SetOffsets(_rect, new float2(-MathF.Min(Widest, width), 0f), new float2(0f, Height));
    }
}
