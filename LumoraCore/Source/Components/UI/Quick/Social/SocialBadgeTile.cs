// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Helio.UI;
using Helio.UI.Layout;
using Helio.UI.Listing;
using Lumora.Core.Math;
using Lumora.Nexus.Cloud.Cdn;

namespace Lumora.Core.Components.UI;

// one badge on someone's profile, its mark in the badge colour, the name and where it came from
internal sealed class SocialBadgeTile
{
    public const float Height = 62f;
    private const float Mark = 36f;

    public readonly Slot Slot;
    private readonly Dashboard _dash;
    private readonly RoundedPanel _mark;
    private readonly Image _glyph;
    private readonly Text _name;
    private readonly Text _line;

    public SocialBadgeTile(Dashboard dash, Slot row, string name)
    {
        _dash = dash;
        Slot = QuickCentre.Box(row, name, 0f, Height);
        var size = Slot.GetComponent<LayoutElement>()!;
        size.MinWidth.Value = 0f;
        size.PreferredWidth.Value = 0f;
        size.FlexibleWidth.Value = 1f;
        SettingsUI.Panel(Slot, DashTheme.Field, color.Transparent, DashTheme.RadiusCard);
        var mark = SettingsUI.Child(Slot, "Mark", new float2(0f, 0.5f), new float2(0f, 0.5f), new float2(13f, -Mark * 0.5f), new float2(13f + Mark, Mark * 0.5f));
        _mark = SettingsUI.Panel(mark, DashTheme.Surface, color.Transparent, 10f);
        var glyph = SettingsUI.Child(mark, "Glyph", new float2(0.5f, 0.5f), new float2(0.5f, 0.5f), new float2(-10f, -10f), new float2(10f, 10f));
        _glyph = glyph.AttachComponent<Image>();
        _glyph.PreserveAspect.Value = true;
        _glyph.HitTarget.Value = false;
        float left = 13f + Mark + 12f;
        _name = SettingsUI.Label(Slot, "Name", dash.FontSemibold.Target ?? dash.Font.Target, 14f, DashTheme.Text, TextHorizontalAlignment.Left,
            new float2(0f, 0.5f), new float2(1f, 1f), new float2(left, -1f), new float2(-10f, -8f), shrinkToFit: true);
        _name.VerticalAlignment.Value = TextVerticalAlignment.Bottom;
        _line = SettingsUI.Label(Slot, "Line", dash.Font.Target, DashTheme.FontLabel, DashTheme.TextDim, TextHorizontalAlignment.Left,
            new float2(0f, 0f), new float2(1f, 0.5f), new float2(left, 8f), new float2(-10f, -1f));
        _line.VerticalAlignment.Value = TextVerticalAlignment.Top;
    }

    public void Show(bool shown) => ListingStyle.SetActive(Slot, shown);

    // filler keeps a lone last tile half wide, it draws nothing
    public void Blank()
    {
        ListingStyle.SetActive(Slot, true);
        foreach (var child in Slot.Children)
            ListingStyle.SetActive(child, false);
        Slot.GetComponent<RoundedPanel>()!.Color.Value = color.Transparent;
    }

    public void Bind(ProfileBadgeInfo badge)
    {
        ListingStyle.SetActive(Slot, true);
        foreach (var child in Slot.Children)
            ListingStyle.SetActive(child, true);
        SettingsUI.SetFill(Slot.GetComponent<RoundedPanel>()!, DashTheme.Field);
        var tint = ProfileBadgeLook.Tint(badge);
        SettingsUI.SetPaint(_mark, BigPaint.Soft(tint), BigPaint.SoftRim(tint));
        _glyph.Texture.Target = _dash.IconProvider(ProfileBadgeLook.Icon(badge));
        SettingsUI.SetTint(_glyph, tint);
        ListingStyle.SetText(_name, ProfileBadgeLook.Name(badge));
        string line = ProfileBadgeLook.Line(badge);
        ListingStyle.SetText(_line, line);
        ListingStyle.SetActive(_line.Slot, line.Length > 0);
    }
}
