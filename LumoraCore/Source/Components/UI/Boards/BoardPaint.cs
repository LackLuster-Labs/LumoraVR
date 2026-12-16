// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Localization;
using Lumora.Core.Math;

namespace Lumora.Core.Components.UI.Boards;

// hues go on thin. colours blend in linear so a few percent already shows as a lot. no red, that one means delete - xlinka
internal static class BoardPaint
{
    public static readonly BoardColour[] All =
    {
        BoardColour.Plain, BoardColour.Violet, BoardColour.Blue, BoardColour.Teal, BoardColour.Green, BoardColour.Yellow, BoardColour.Pink,
    };

    public static color Hue(BoardColour colour) => colour switch
    {
        BoardColour.Violet => DashTheme.Accent,
        BoardColour.Blue => DashTheme.IconBlue,
        BoardColour.Teal => DashTheme.IconTeal,
        BoardColour.Green => DashTheme.Positive,
        BoardColour.Yellow => DashTheme.Warning,
        BoardColour.Pink => DashTheme.IconPink,
        _ => DashTheme.TextMuted,
    };

    public static color Dot(BoardColour colour)
        => colour == BoardColour.Plain ? DashTheme.TextMuted : color.Lerp(DashTheme.Surface, Hue(colour), 0.62f);

    public static color Card(BoardColour colour) => Over(DashTheme.Surface, colour, 0.025f);

    public static color CardHover(BoardColour colour) => Over(DashTheme.SurfaceHover, colour, 0.035f);

    public static color Sheet(BoardColour colour) => Over(DashTheme.Panel, colour, 0.045f);

    private static color Over(in color ground, BoardColour colour, float share)
        => colour == BoardColour.Plain ? ground : color.Lerp(ground, Hue(colour), share).WithAlpha(ground.a);

    public static LocaleText Name(BoardColour colour) => colour switch
    {
        BoardColour.Violet => BoardLocale.Violet,
        BoardColour.Blue => BoardLocale.Blue,
        BoardColour.Teal => BoardLocale.Teal,
        BoardColour.Green => BoardLocale.Green,
        BoardColour.Yellow => BoardLocale.Yellow,
        BoardColour.Pink => BoardLocale.Pink,
        _ => BoardLocale.Plain,
    };
}
