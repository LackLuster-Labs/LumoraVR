// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Helio.UI;
using Helio.UI.Listing;
using Lumora.Core.Math;

namespace Lumora.Core.Components.UI;

internal sealed class SettingsSegments
{
    // minimum option width when its words were not measured
    public const float PillMin = 60f;
    private const float LineGap = 3f;

    private readonly Slot _strip;
    private readonly SettingsFonts _fonts;
    private readonly List<SettingsChip> _chips = new();

    public SettingsSegments(Slot strip, SettingsFonts fonts)
    {
        _strip = strip;
        _fonts = fonts;
        SettingsUI.Panel(strip, DashTheme.Field, BigPaint.CardRim, SettingsMetrics.ControlRadius);
    }

    public Slot Slot => _strip;

    public static Slot Strip(Slot control)
        => SettingsUI.Child(control, "Segments", new float2(0f, 0.5f), new float2(1f, 0.5f),
            new float2(0f, -SettingsMetrics.ControlHeight * 0.5f), new float2(0f, SettingsMetrics.ControlHeight * 0.5f));

    public void Add(Action<int> pick)
    {
        int index = _chips.Count;
        var host = SettingsUI.Child(_strip, "Segment", float2.Zero, float2.One, float2.Zero, float2.Zero);
        var chip = SettingsChip.Build(host, _fonts.Medium, SettingsMetrics.StripSize, DashTheme.RadiusChip);
        host.ActiveSelf.Value = false;
        chip.Button.Clicked += (_, _) => pick(index);
        _chips.Add(chip);
    }

    public void Grow(int count, Action<int> pick)
    {
        while (_chips.Count < count)
            Add(pick);
    }

    public static int PerLine(SettingsRowFit? fit, int count)
    {
        if (fit == null || !fit.Measured || count <= 1)
            return System.Math.Max(1, count);
        float width = fit.ControlWidth - SettingsMetrics.StripPad * 2f;
        int fits = System.Math.Clamp((int)MathF.Floor(width / PillMin), 1, count);
        int lines = (count + fits - 1) / fits;
        return (count + lines - 1) / lines;
    }

    public static int Lines(int count, int perLine) => System.Math.Max(1, (count + perLine - 1) / System.Math.Max(1, perLine));

    public static float BlockHeight(int lines)
        => SettingsMetrics.StripPad * 2f + lines * SettingsMetrics.ControlBand + (lines - 1) * LineGap;

    public static float BlockHeight(SettingsRowFit? fit, int count)
        => BlockHeight(Lines(count, PerLine(fit, count)));

    public void Layout(SettingsRowFit? fit, int count)
    {
        if (fit == null)
        {
            Layout(count);
            return;
        }
        var strip = SettingsUI.Rect(_strip);
        int perLine = PerLine(fit, count);
        float half = BlockHeight(Lines(count, perLine)) * 0.5f;
        SettingsUI.SetAnchors(strip, new float2(0f, 0.5f), new float2(1f, 0.5f));
        SettingsUI.SetOffsets(strip, new float2(0f, -half), new float2(0f, half));
        const float pad = SettingsMetrics.StripPad;
        for (int i = 0; i < _chips.Count; i++)
        {
            bool used = i < count;
            ListingStyle.SetActive(_chips[i].Slot, used);
            if (!used)
                continue;
            float from = i % perLine / (float)perLine, to = (i % perLine + 1) / (float)perLine;
            float top = pad + i / perLine * (SettingsMetrics.ControlBand + LineGap);
            var rect = SettingsUI.Rect(_chips[i].Slot);
            SettingsUI.SetAnchors(rect, new float2(from, 1f), new float2(to, 1f));
            SettingsUI.SetOffsets(rect, new float2(pad - pad * 2f * from, -(top + SettingsMetrics.ControlBand)), new float2(pad - pad * 2f * to, -top));
        }
    }

    public void Layout(int count)
    {
        const float pad = SettingsMetrics.StripPad;
        for (int i = 0; i < _chips.Count; i++)
        {
            bool used = i < count;
            ListingStyle.SetActive(_chips[i].Slot, used);
            if (!used)
                continue;
            float from = i / (float)count, to = (i + 1) / (float)count;
            var rect = SettingsUI.Rect(_chips[i].Slot);
            SettingsUI.SetAnchors(rect, new float2(from, 0f), new float2(to, 1f));
            SettingsUI.SetOffsets(rect, new float2(pad - pad * 2f * from, pad), new float2(pad - pad * 2f * to, -pad));
        }
    }

    // widths come from Share
    public void Layout(float[] widths)
    {
        float x = SettingsMetrics.StripPad;
        for (int i = 0; i < _chips.Count; i++)
        {
            bool used = i < widths.Length;
            ListingStyle.SetActive(_chips[i].Slot, used);
            if (!used)
                continue;
            var rect = SettingsUI.Rect(_chips[i].Slot);
            SettingsUI.SetAnchors(rect, float2.Zero, new float2(0f, 1f));
            SettingsUI.SetOffsets(rect, new float2(x, SettingsMetrics.StripPad), new float2(x + widths[i], -SettingsMetrics.StripPad));
            x += widths[i];
        }
    }

    // equal widths when every word fits one, else the spare room is split evenly. null = they dont fit on one line
    public static float[]? Share(SettingsRowFit fit, SettingsFonts fonts, IReadOnlyList<string> options, float width)
    {
        const float around = 18f;
        float room = width - SettingsMetrics.StripPad * 2f, total = 0f, widest = 0f;
        var widths = new float[options.Count];
        for (int i = 0; i < widths.Length; i++)
        {
            widths[i] = fit.MeasureWidth(fonts.Medium, options[i], SettingsMetrics.StripSize) + around;
            total += widths[i];
            widest = MathF.Max(widest, widths[i]);
        }
        if (total > room)
            return null;
        bool even = widest * widths.Length <= room;
        for (int i = 0; i < widths.Length; i++)
            widths[i] = even ? room / widths.Length : widths[i] + (room - total) / widths.Length;
        return widths;
    }

    public void Paint(int index, string label, bool active, bool interactable)
    {
        if (index < 0 || index >= _chips.Count)
            return;
        var chip = _chips[index];
        ListingStyle.SetText(chip.Text, label);
        PaintOption(chip, active, interactable);
    }

    public static void PaintOption(SettingsChip chip, bool active, bool interactable)
    {
        if (active)
            chip.SetPaint(interactable ? DashTheme.Accent : DashTheme.SurfacePressed, DashTheme.AccentHover, color.Transparent, interactable ? DashTheme.OnAccent : DashTheme.TextMuted);
        else
            chip.SetPaint(color.Transparent, DashTheme.SurfaceHover, color.Transparent, interactable ? DashTheme.TextDim : DashTheme.TextMuted);
        chip.SetInteractable(interactable);
    }
}
