// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Helio.UI;
using Helio.UI.Listing;
using Lumora.Core.Localization;
using Lumora.Core.Math;

namespace Lumora.Core.Components.UI;

[ComponentCategory("Hidden")]
[UserspaceOnly]
public sealed class DashModeButton : UIComponent
{
    private const float Inset = 11f;
    private const float Icon = 16f;
    private const float Gap = 7f;

    private readonly SettingsRowFit _fit = new();
    private Dashboard? _dash;
    private RoundedPanel? _plate;
    private Image? _glyph;
    private Text? _word;
    private bool _hovered;
    private string? _measured;
    private bool _measuredReady;
    private float _width;

    public Button? Button { get; private set; }
    public string Shown => _word?.Content.Value ?? string.Empty;

    // room for the full label in the current language, the bar has to leave this much
    public float Width
    {
        get
        {
            string word = Shown;
            var font = _dash?.FontSemibold.Target ?? _dash?.Font.Target;
            bool ready = font?.Asset is { IsValid: true };
            if (word != _measured || ready != _measuredReady)
            {
                _measured = word;
                _measuredReady = ready;
                _width = Inset + Icon + Gap + _fit.MeasureWidth(font, word, DashTheme.FontSmall) + Inset + 1f;
            }
            return _width;
        }
    }

    internal void Setup(Dashboard dash)
    {
        _dash = dash;
        Slot.AttachComponent<DrawBatchRoot>();
        _plate = SettingsUI.Panel(Slot, DashTheme.SurfaceHover, BigPaint.Mix(DashTheme.Panel, color.White, 0.26f), DashTheme.RadiusControl);
        var glyph = SettingsUI.Child(Slot, "Glyph", new float2(0f, 0.5f), new float2(0f, 0.5f),
            new float2(Inset, -Icon * 0.5f), new float2(Inset + Icon, Icon * 0.5f));
        _glyph = glyph.AttachComponent<Image>();
        _glyph.Texture.Target = dash.IconProvider("maximize");
        _glyph.PreserveAspect.Value = true;
        _glyph.HitTarget.Value = false;
        _word = SettingsUI.Label(Slot, "Word", dash.FontSemibold.Target ?? dash.Font.Target, DashTheme.FontSmall, DashTheme.Text,
            TextHorizontalAlignment.Left, float2.Zero, float2.One, new float2(Inset + Icon + Gap, 0f), new float2(-4f, 0f));
        _word.HitTarget.Value = false;
        LocaleTextRegistry.Bind(_word, QuickLocale.ToSimple);
        var button = Slot.AttachComponent<RoundedButton>();
        button.CornerRadius.Value = DashTheme.RadiusControl;
        button.Clicked += (_, _) => EngineSettings.UiMode = EngineSettings.InterfaceMode.Simple;
        button.HoverEntered += _ => { _hovered = true; Paint(); };
        button.HoverExited += _ => { _hovered = false; Paint(); };
        Button = button;
        Paint();
    }

    // a phones bar has no room for the words so they go in the tip
    internal void SetIconOnly(bool iconOnly)
    {
        if (_word == null || _glyph == null || Button == null)
            return;
        ListingStyle.SetActive(_word.Slot, !iconOnly);
        float left = iconOnly ? (DashTopBar.Control - Icon) * 0.5f : Inset;
        SettingsUI.SetOffsets(SettingsUI.Rect(_glyph.Slot), new float2(left, -Icon * 0.5f), new float2(left + Icon, Icon * 0.5f));
        string tip = iconOnly ? Shown : string.Empty;
        if (Button.Tip.Value != tip)
            Button.Tip.Value = tip;
    }

    private void Paint()
    {
        if (_plate == null || _plate.IsDestroyed || _glyph == null)
            return;
        SettingsUI.SetFill(_plate, _hovered ? DashTheme.SurfacePressed : DashTheme.SurfaceHover);
        SettingsUI.SetTint(_glyph, _hovered ? DashTheme.Text : DashTheme.GlyphInk(QuickMenu.HomeHue));
    }
}
