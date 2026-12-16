// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Helio.UI;
using Helio.UI.Listing;
using Lumora.Core.Math;

namespace Lumora.Core.Components.UI;

internal sealed class VehicleBar
{
    public enum Look
    {
        TwoWay,
        OneWay,
        Mark,
    }

    public const float Height = 10f;
    private const float MarkWidth = 6f;

    private readonly RoundedPanel _fill;
    private readonly RectTransform _fillRect;
    private readonly RectTransform _bandRect;
    private readonly Slot _band;
    private readonly Slot _tick;

    public Slot Slot { get; }

    private VehicleBar(Slot slot, Slot band, Slot tick, RoundedPanel fill)
    {
        Slot = slot;
        _band = band;
        _bandRect = SettingsUI.Rect(band);
        _tick = tick;
        _fill = fill;
        _fillRect = SettingsUI.Rect(fill.Slot);
    }

    public static VehicleBar Build(Slot host)
    {
        SettingsUI.Panel(host, DashTheme.Field, BigPaint.CardRim, Height * 0.5f);
        var band = SettingsUI.Child(host, "Dead zone", float2.Zero, float2.One, float2.Zero, float2.Zero);
        SettingsUI.Panel(band, DashTheme.SurfacePressed, color.Transparent, Height * 0.5f);
        var tick = SettingsUI.Child(host, "Middle", new float2(0.5f, 0f), new float2(0.5f, 1f), new float2(-0.5f, -3f), new float2(0.5f, 3f));
        tick.AttachComponent<Image>().Tint.Value = DashTheme.TextMuted;
        var fill = SettingsUI.Child(host, "Value", float2.Zero, float2.One, float2.Zero, float2.Zero);
        return new VehicleBar(host, band, tick, SettingsUI.Panel(fill, DashTheme.Accent, color.Transparent, Height * 0.5f));
    }

    public void Show(Look look, float value, float deadzone, bool lit)
    {
        // a two hundredth of the bar is less than a pixel, anything smaller only redraws it
        value = MathF.Round(System.Math.Clamp(value, -1f, 1f) * 200f) / 200f;
        bool band = look != Look.Mark && deadzone > 0f;
        ListingStyle.SetActive(_band, band);
        ListingStyle.SetActive(_tick, look != Look.OneWay);
        float from, to;
        switch (look)
        {
            case Look.OneWay:
                from = 0f;
                to = value;
                if (band)
                    SettingsUI.SetAnchors(_bandRect, float2.Zero, new float2(deadzone, 1f));
                break;
            case Look.TwoWay:
                from = 0.5f + MathF.Min(value, 0f) * 0.5f;
                to = 0.5f + MathF.Max(value, 0f) * 0.5f;
                if (band)
                    SettingsUI.SetAnchors(_bandRect, new float2(0.5f - deadzone * 0.5f, 0f), new float2(0.5f + deadzone * 0.5f, 1f));
                break;
            default:
                from = to = (value + 1f) * 0.5f;
                break;
        }
        bool mark = look == Look.Mark;
        ListingStyle.SetActive(_fill.Slot, mark || to > from);
        SettingsUI.SetAnchors(_fillRect, new float2(from, 0f), new float2(to, 1f));
        // the mark stays inside the track at both ends
        float left = mark ? -MarkWidth * from : 0f;
        SettingsUI.SetOffsets(_fillRect, new float2(left, mark ? -2f : 0f), new float2(mark ? left + MarkWidth : 0f, mark ? 2f : 0f));
        SettingsUI.SetFill(_fill, lit ? DashTheme.Accent : DashTheme.TextDim);
    }
}
