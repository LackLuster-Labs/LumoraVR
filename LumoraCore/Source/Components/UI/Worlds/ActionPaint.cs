// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Math;

namespace Lumora.Core.Components.UI.Worlds;

// world buttons wear their action's own colour, the same one the ring and the orb menu use for it. the primary one in
// a row is the solid fill, the rest a soft wash of their hue with the hue as ink. red stays for closing and leaving
internal static class ActionPaint
{
    public static void Soft(PillButton pill, int slot)
    {
        var hue = ActionColour.Of(slot);
        pill.SetPaint(hue.WithAlpha(0.20f), hue.WithAlpha(0.32f), hue.WithAlpha(0.55f), DashTheme.GlyphInk(hue));
    }

    public static void Solid(PillButton pill, int slot)
    {
        var hue = ActionColour.Of(slot);
        var hover = color.Lerp(hue, DashTheme.Text, 0.18f);
        var pressed = color.Lerp(hue, DashTheme.Backdrop, 0.2f);
        pill.SetPaint(hue, hover, pressed, DashTheme.TextOnLight);
    }

    public static void Danger(PillButton pill)
    {
        var red = ActionColour.Destroy;
        pill.SetPaint(red.WithAlpha(0.18f), red.WithAlpha(0.3f), red.WithAlpha(0.5f), color.Lerp(red, DashTheme.Text, 0.25f));
    }

    public static void Plain(PillButton pill)
        => pill.SetPaint(DashTheme.Surface, DashTheme.SurfaceHover, DashTheme.SurfacePressed, DashTheme.Text);

    public static void Pick(PillButton pill, bool picked)
    {
        if (picked)
            pill.SetPaint(DashTheme.Accent, DashTheme.AccentHover, DashTheme.AccentPressed, DashTheme.OnAccent);
        else
            pill.SetPaint(DashTheme.Surface, DashTheme.SurfaceHover, DashTheme.SurfacePressed, DashTheme.TextDim);
    }

    // full sessions read red, nearly full amber, the rest calm
    public static color Fullness(int active, int max)
    {
        if (max <= 0)
            return DashTheme.TextMuted;
        if (active >= max)
            return DashTheme.Negative;
        return active >= max * 0.75f ? DashTheme.Warning : DashTheme.Positive;
    }
}
