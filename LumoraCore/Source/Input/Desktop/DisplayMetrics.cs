// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Math;

namespace Lumora.Core.Input;

// window and screen sizes are pixels; Known remains false until the platform reports
// windowless platforms may never report, so callers must handle unknown metrics - xlinka
public sealed class DisplayMetrics
{
    public bool Known { get; private set; }

    // drawable size
    public int2 Window { get; private set; }

    // top-left on the desktop, same pixels as the mouse's desktop position
    public int2 WindowPosition { get; private set; }

    // size of the screen the window is on
    public int2 Screen { get; private set; }

    public void Report(int2 window, int2 windowPosition, int2 screen)
    {
        if (window.x <= 0 || window.y <= 0)
            return;
        Window = window;
        WindowPosition = windowPosition;
        Screen = screen;
        Known = true;
    }
}
