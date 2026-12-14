// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;

namespace Lumora.Core.Input;

// a phone is held in the hand and pressed with a thumb, so the dash and the ring there take their size from the
// screens density, not its pixel count. monitors, headsets and the deck never get past Applies - xlinka
public static class HandheldScreen
{
    // one dash design unit in density independent pixels, a 160th of an inch each
    public const float DpPerUnit = 1.2f;
    // smallest canvas the dash still lays out on. narrower runs the status island into the top bar's right buttons,
    // shorter stacks the desk cards on each other
    public const float MinCanvasWide = 896f;
    public const float MinCanvasHigh = 360f;
    // a press that just misses a control reaches it inside a target this wide
    public const float TouchTargetMm = 9f;

    public static bool Applies(InputInterface? input)
        => Engine.IsHandheld && input != null && !input.IsVRActive && input.Display.Known && input.Display.Dpi > 0f;

    // share of the desktop design the dash lays out on here, 1 anywhere but a phone. the canvas keeps the window
    // shape, wider than the design grows across and narrower grows down, so the floor depends on which. the ring has
    // no layout to keep and skips the floor
    // size is the UI size setting on top of that, 1 keeps this screen's own size on any screen, more shows the dash
    // bigger on fewer units and less smaller on more. never under the floor, past it the dash stays as big as it can
    // still lay out - xlinka
    public static float Compact(InputInterface? input, float designWidth, float designHeight, bool layoutFloor = true, float size = 1f)
    {
        bool phone = Applies(input);
        if ((!phone && size == 1f) || input == null || designWidth <= 0f || designHeight <= 0f)
            return 1f;
        var display = input.Display;
        float aspect = display.Known && display.Window.x > 0 && display.Window.y > 0
            ? (float)display.Window.x / display.Window.y
            : designWidth / designHeight;
        bool wide = aspect >= designWidth / designHeight;
        float across = wide ? designHeight * aspect : designWidth;
        float down = wide ? designHeight : designWidth / aspect;
        float floor = layoutFloor ? MathF.Min(1f, MathF.Max(MinCanvasWide / across, MinCanvasHigh / down)) : 0.1f;
        float own = 1f;
        if (phone)
        {
            float pixelsPerUnit = display.Dpi / 160f * DpPerUnit;
            float fit = MathF.Min(display.Window.x / designWidth, display.Window.y / designHeight);
            own = MathF.Min(fit / pixelsPerUnit, 1f);
        }
        return MathF.Max(own / SettingsCatalog.UiSize.Clamp(size), floor);
    }

    // canvas units in a millimetre of screen for a canvas stretched this many units over the window height, 0 off a
    // phone
    public static float UnitsPerMillimetre(InputInterface? input, float canvasHigh)
    {
        if (!Applies(input) || canvasHigh <= 0f)
            return 0f;
        var display = input!.Display;
        return display.Dpi / 25.4f * canvasHigh / display.Window.y;
    }
}
