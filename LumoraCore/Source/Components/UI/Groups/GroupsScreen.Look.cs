// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Helio.UI;
using Lumora.Core.Localization;
using Lumora.Core.Math;

namespace Lumora.Core.Components.UI;

public sealed partial class GroupsScreen
{
    private const float SideRoom = 20f;
    private const float TopRoom = 16f;
    private const float FootRoom = 14f;
    private const float HeadRow = 32f;
    private const float HeadGap = 8f;
    internal static readonly color Hue = ActionColour.Of(ActionColour.Groups);

    private Slot? _searchHost;
    private Slot? _listRefresh;
    private Slot? _listSwitch;
    private Slot? _listArea;

    private void LayListHead(float room)
    {
        if (_searchHost == null || _listRefresh == null || _listSwitch == null || _newButton == null || _listArea == null)
            return;
        float newWidth = MathF.Min(room * 0.5f, BigAction.WidthFor(GroupsLocale.NewGroup.Resolve()));
        SettingsUI.SetOffsets(SettingsUI.Rect(_searchHost), new float2(0f, -HeadRow), new float2(-(HeadRow + HeadGap), 0f));
        SettingsUI.SetOffsets(SettingsUI.Rect(_listRefresh), new float2(-HeadRow, -HeadRow), float2.Zero);
        const float top = HeadRow + HeadGap;
        SettingsUI.SetOffsets(SettingsUI.Rect(_listSwitch), new float2(0f, -(top + HeadRow)), new float2(-(newWidth + HeadGap), -top));
        SettingsUI.SetOffsets(SettingsUI.Rect(_newButton.Slot), new float2(-newWidth, -(top + HeadRow)), new float2(0f, -top));
        SettingsUI.SetOffsets(SettingsUI.Rect(_listArea), float2.Zero, new float2(0f, -(top + HeadRow + 10f)));
    }

    private float AddPill(Slot strip, string name, LocaleText label, bool lit, bool danger, bool represented, Action onClick, bool enabled, float x)
    {
        string icon = name switch
        {
            "Accept" => "check",
            "Decline" => "close",
            "InviteFriend" => "friends",
            "Represent" => represented ? "check" : "star",
            "Leave" => "leave",
            _ => enabled ? "groups" : "session",
        };
        float width = BigAction.WidthFor(label.Resolve());
        var host = SettingsUI.Child(strip, name, float2.Zero, new float2(0f, 1f), new float2(x, 0f), new float2(x + width, 0f));
        var button = new BigAction(_dashboard!, host, icon, label, Hue, danger ? BigAction.Look.Danger : lit ? BigAction.Look.Main : BigAction.Look.Plain, onClick);
        if (!enabled)
            button.SetAvailable(false);
        return width;
    }

    private static void PaintTab(SettingsChip chip, string label, bool on)
    {
        Helio.UI.Listing.ListingStyle.SetText(chip.Text, label);
        if (on)
            chip.SetPaint(BigPaint.On(Hue), BigPaint.On(Hue, true), BigPaint.OnRim(Hue), DashTheme.Text);
        else
            chip.SetPaint(color.Transparent, DashTheme.Surface, color.Transparent, DashTheme.TextDim);
    }

    internal static void Paint(SettingsChip chip, bool danger, bool lit)
    {
        if (danger)
            chip.SetPaint(DashTheme.Surface, BigPaint.Soft(DashTheme.Negative), BigPaint.CardRim, DashTheme.NegativeHover);
        else if (lit)
            chip.SetPaint(BigPaint.On(Hue), BigPaint.On(Hue, true), BigPaint.OnRim(Hue), DashTheme.Text);
        else
            chip.SetPaint(DashTheme.Surface, DashTheme.SurfaceHover, BigPaint.CardRim, DashTheme.TextDim);
    }
}
