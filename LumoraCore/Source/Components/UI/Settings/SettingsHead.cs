// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Helio.UI;
using Helio.UI.Listing;
using Lumora.Core.Assets;
using Lumora.Core.Math;

namespace Lumora.Core.Components.UI;

internal sealed class SettingsHead
{
    private const float TitleSize = 20f;
    private const float LineSize = 12.5f;
    private const float LineGap = 2f;
    private const float BackSize = 30f;
    private const float BackGap = 11f;
    private const float Arrow = 13f;

    public readonly Slot Slot;
    public readonly Slot BackSlot;
    private readonly Text _title;
    private readonly Text _line;
    private readonly SettingsFonts _fonts;
    private readonly SettingsRowFit _fit;
    private float _laid = -1f;
    private float _height;
    private int _measures;

    public string Title => _title.Content.Value;
    public string Line => _line.Content.Value;

    public SettingsHead(Slot host, SettingsFonts fonts, SettingsRowFit fit, Func<string, IAssetProvider<TextureAsset>?> icons, Action back)
    {
        Slot = host;
        _fonts = fonts;
        _fit = fit;
        host.AttachComponent<DrawBatchRoot>();
        var corner = new float2(0f, 1f);
        _title = SettingsUI.Label(host, "Title", fonts.Strong, TitleSize, DashTheme.Text, TextHorizontalAlignment.Left, corner, corner, float2.Zero, float2.Zero, shrinkToFit: true);
        _title.HitTarget.Value = false;
        _line = SettingsUI.Label(host, "Line", fonts.Body, LineSize, DashTheme.TextDim, TextHorizontalAlignment.Left, corner, corner, float2.Zero, float2.Zero);
        _line.WordWrap.Value = true;
        _line.Ellipsis.Value = false;
        _line.HitTarget.Value = false;

        BackSlot = SettingsUI.Child(host, "Back", corner, corner, float2.Zero, float2.Zero);
        var plate = SettingsUI.Panel(BackSlot, DashTheme.Surface, BigPaint.CardRim, DashTheme.RadiusControl);
        var middle = new float2(0.5f, 0.5f);
        var glyph = SettingsUI.Child(BackSlot, "Glyph", middle, middle, new float2(-Arrow * 0.5f, -Arrow * 0.5f), new float2(Arrow * 0.5f, Arrow * 0.5f)).AttachComponent<Image>();
        glyph.Texture.Target = icons("back")!;
        glyph.PreserveAspect.Value = true;
        glyph.HitTarget.Value = false;
        glyph.Tint.Value = DashTheme.Text;
        var button = BackSlot.AttachComponent<RoundedButton>();
        button.CornerRadius.Value = DashTheme.RadiusControl;
        button.HoverEntered += _ => SettingsUI.SetFill(plate, DashTheme.SurfaceHover);
        button.HoverExited += _ => SettingsUI.SetFill(plate, DashTheme.Surface);
        button.Clicked += (_, _) => back();
        BackSlot.ActiveSelf.Value = false;
    }

    public void Show(string title, string line, bool back)
    {
        ListingStyle.SetText(_title, title);
        ListingStyle.SetText(_line, line);
        ListingStyle.SetActive(_line.Slot, line.Length > 0);
        ListingStyle.SetActive(BackSlot, back);
        _laid = -1f;
    }

    // returns the height at that width
    public float Layout(float width)
    {
        if (width == _laid && _measures == _fit.Measures)
            return _height;
        _laid = width;
        _measures = _fit.Measures;
        bool back = BackSlot.ActiveSelf.Value;
        float left = back ? BackSize + BackGap : 0f, room = MathF.Max(40f, width - left);
        float title = MathF.Ceiling(SettingsRowFit.LineOf(_fonts.Strong, TitleSize * EngineSettings.TextScale));
        float line = _line.Content.Value.Length == 0 ? 0f : _fit.Block(_fonts.Body, _line.Content.Value, LineSize * EngineSettings.TextScale, room);
        float height = title + (line > 0f ? LineGap + line : 0f);
        if (back)
            height = MathF.Max(height, BackSize);
        _height = height;
        float top = (height - title - (line > 0f ? LineGap + line : 0f)) * 0.5f;
        SettingsUI.Place(_title.Slot, left, top, room, title);
        SettingsUI.Place(_line.Slot, left, top + title + LineGap, room, line);
        SettingsUI.Place(BackSlot, 0f, (height - BackSize) * 0.5f, BackSize, BackSize);
        return height;
    }
}
