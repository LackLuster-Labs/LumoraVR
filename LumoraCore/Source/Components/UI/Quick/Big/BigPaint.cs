// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Math;

namespace Lumora.Core.Components.UI;

// alpha blends in linear light and a hue comes out far louder than its share, absolute pain
// so the big menu mixes its colours here by eye and paints them solid - xlinka
internal static class BigPaint
{
    public static color Mix(in color ground, in color hue, float share)
    {
        var a = ground.ToGamma();
        var b = hue.ToGamma();
        return new color(a.r + (b.r - a.r) * share, a.g + (b.g - a.g) * share, a.b + (b.b - a.b) * share, 1f).ToLinear();
    }

    // selected row or tab
    public static color On(in color hue, bool hovered = false) => Mix(DashTheme.Panel, hue, hovered ? 0.28f : 0.22f);

    public static color OnRim(in color hue) => Mix(DashTheme.Panel, hue, 0.7f);

    public static color Soft(in color hue, bool hovered = false) => Mix(DashTheme.Panel, hue, hovered ? 0.24f : 0.15f);

    public static color Main(in color hue, bool hovered = false) => Mix(DashTheme.Panel, hue, hovered ? 0.42f : 0.3f);

    public static color SoftRim(in color hue, bool hovered = false) => Mix(DashTheme.Panel, hue, hovered ? 0.75f : 0.58f);

    public static readonly color Card = Mix(DashTheme.Panel, DashTheme.Surface, 0.66f);
    public static readonly color CardHover = DashTheme.SurfaceHover;
    public static readonly color CardRim = Mix(DashTheme.Panel, color.White, 0.11f);
    public static readonly color Rule = Mix(DashTheme.Panel, color.White, 0.08f);

    // rows that arent picked, a step above dim so a column of them still reads as clickable
    public static readonly color RowWord = Mix(DashTheme.TextDim, DashTheme.Text, 0.45f);
    public static readonly color RowGlyph = Mix(DashTheme.TextMuted, DashTheme.TextDim, 0.55f);
}
