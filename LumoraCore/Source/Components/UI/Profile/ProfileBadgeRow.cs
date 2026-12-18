// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Helio.UI;
using Helio.UI.Layout;
using Helio.UI.Listing;
using Lumora.Core.Math;
using Lumora.Nexus.Cloud.Cdn;

namespace Lumora.Core.Components.UI;

// a badge in the editor. a From Lumora one has a fixed Always shown mark, never a switch, so it can't even look pickable
internal sealed class ProfileBadgeRow
{
    public const float Height = 56f;
    private const float Mark = 32f;
    private const float Side = 12f;
    private const float ChipWidth = 132f;

    public readonly Slot Slot;
    public ProfileBadgeInfo Badge { get; private set; } = new();
    private readonly Dashboard _dash;
    private readonly RoundedPanel _plate;
    private readonly RoundedPanel _markPlate;
    private readonly Image _glyph;
    private readonly Text _name;
    private readonly Text _line;
    private readonly Slot _switchHost;
    private readonly ToggleSwitch _switch;
    private readonly Slot _chip;
    private readonly RoundedButton _button;
    private bool _hovered;
    private bool _on;
    private bool _open = true;

    public ProfileBadgeRow(Dashboard dash, Slot column, string name, Action<ProfileBadgeRow> press)
    {
        _dash = dash;
        Slot = QuickCentre.Box(column, name, 0f, Height);
        Slot.GetComponent<LayoutElement>()!.FlexibleWidth.Value = 1f;
        Slot.AttachComponent<DrawBatchRoot>();
        _plate = SettingsUI.Panel(Slot, BigPaint.Card, BigPaint.CardRim, DashTheme.RadiusControl);

        var mark = SettingsUI.Child(Slot, "Mark", new float2(0f, 0.5f), new float2(0f, 0.5f), new float2(Side, -Mark * 0.5f), new float2(Side + Mark, Mark * 0.5f));
        _markPlate = SettingsUI.Panel(mark, DashTheme.Field, color.Transparent, 9f);
        var glyph = SettingsUI.Child(mark, "Glyph", new float2(0.5f, 0.5f), new float2(0.5f, 0.5f), new float2(-9f, -9f), new float2(9f, 9f));
        _glyph = glyph.AttachComponent<Image>();
        _glyph.PreserveAspect.Value = true;
        _glyph.HitTarget.Value = false;
        _glyph.Texture.Target = dash.IconProvider("star");

        float left = Side + Mark + 12f;
        var semibold = dash.FontSemibold.Target ?? dash.Font.Target;
        _name = SettingsUI.Label(Slot, "Name", semibold, 14f, DashTheme.Text, TextHorizontalAlignment.Left,
            new float2(0f, 0.5f), new float2(1f, 1f), new float2(left, -1f), new float2(-(ChipWidth + Side * 2f), -7f), shrinkToFit: true);
        _name.VerticalAlignment.Value = TextVerticalAlignment.Bottom;
        _name.HitTarget.Value = false;
        _line = SettingsUI.Label(Slot, "Line", dash.Font.Target, DashTheme.FontLabel, DashTheme.TextDim, TextHorizontalAlignment.Left,
            new float2(0f, 0f), new float2(1f, 0.5f), new float2(left, 7f), new float2(-(ChipWidth + Side * 2f), -1f));
        _line.VerticalAlignment.Value = TextVerticalAlignment.Top;
        _line.HitTarget.Value = false;

        _switchHost = SettingsUI.Child(Slot, "Switch", new float2(1f, 0.5f), new float2(1f, 0.5f),
            new float2(-(Side + ToggleSwitch.TrackWidth), -ToggleSwitch.TrackHeight * 0.5f), new float2(-Side, ToggleSwitch.TrackHeight * 0.5f));
        _switch = ToggleSwitch.Build(_switchHost, dash.Font.Target, worded: false);

        _chip = SettingsUI.Child(Slot, "Always", new float2(1f, 0.5f), new float2(1f, 0.5f), new float2(-(Side + ChipWidth), -12f), new float2(-Side, 12f));
        SettingsUI.Panel(_chip, BigPaint.Soft(DashTheme.IconTeal), BigPaint.SoftRim(DashTheme.IconTeal), 12f);
        var chipRow = QuickCentre.Row(_chip, "Group", 5f);
        QuickCentre.Glyph(chipRow, dash, "Lock", "lock", 11f, DashTheme.IconTeal);
        var always = QuickCentre.Word(chipRow, "Word", semibold, DashTheme.FontLabel, DashTheme.IconTeal);
        LocaleTextRegistry.Bind(always, ProfileLocale.BadgesAlways);
        _chip.ActiveSelf.Value = false;

        _button = Slot.AttachComponent<RoundedButton>();
        _button.CornerRadius.Value = DashTheme.RadiusControl;
        _button.Clicked += (_, _) =>
        {
            if (!Badge.IsLumora)
                press(this);
        };
        _button.HoverEntered += _ => { _hovered = true; Paint(); };
        _button.HoverExited += _ => { _hovered = false; Paint(); };
    }

    public bool On => _on;

    // open = another can still be picked, a full set greys the switches that are off
    public void Bind(ProfileBadgeInfo badge, bool on, bool open)
    {
        Badge = badge;
        _on = on;
        _open = open;
        var tint = ProfileBadgeLook.Tint(badge);
        _glyph.Texture.Target = _dash.IconProvider(ProfileBadgeLook.Icon(badge));
        SettingsUI.SetTint(_glyph, tint);
        SettingsUI.SetPaint(_markPlate, BigPaint.Soft(tint), BigPaint.SoftRim(tint));
        ListingStyle.SetText(_name, ProfileBadgeLook.Name(badge));
        ListingStyle.SetText(_line, ProfileBadgeLook.Line(badge, own: true));
        bool fixedBadge = badge.IsLumora;
        ListingStyle.SetActive(_chip, fixedBadge);
        ListingStyle.SetActive(_switchHost, !fixedBadge);
        if (!fixedBadge)
            _switch.SetValue(on, on || open);
        Paint();
    }

    private void Paint()
    {
        bool live = !Badge.IsLumora && (_on || _open);
        SettingsUI.SetFill(_plate, _hovered && live ? DashTheme.SurfaceHover : BigPaint.Card);
    }
}
