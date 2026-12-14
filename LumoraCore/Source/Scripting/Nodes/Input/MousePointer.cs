// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Math;
using Lumora.Script;

namespace Lumora.Core.Scripting;

// remote desktop/window pixels stay private: return (0, 0) and (-1, -1) respectively.
// only the window-relative fraction and inWindow flag are shared while inside the window - xlinka
[Node("Input/Mouse/Mouse Position", Capability.Input, Description = "Where a mouse pointer is: desktop and window in pixels, fraction 0 to 1 from the window's top left. User unwired reads this machine's, so in a flow on the host, the host's. Wire User to read that person's from any machine: fraction and inWindow only.",
    Keywords = "cursor, pointer, cursor position")]
public sealed class MousePointer : ReadNode
{
    [return: Port("desktop")]
    public static float2 Run(ScriptContext ctx, out float2 window, out float2 fraction, out bool inWindow, [TellsUnwired] User? user = null)
    {
        window = new float2(-1f, -1f);
        fraction = new float2(-1f, -1f);
        inWindow = false;
        if (!ScriptMouse.Here(ctx, user, out var feed))
        {
            if (feed != null)
                fraction = feed.Fraction(out inWindow);
            return default;
        }
        var input = ScriptInput.Of(ctx);
        var mouse = input?.Mouse;
        if (mouse == null)
            return default;
        var desktop = mouse.DesktopPosition.Value;
        var display = input!.Display;
        if (display.Known)
        {
            window = new float2(desktop.x - display.WindowPosition.x, desktop.y - display.WindowPosition.y);
            fraction = new float2(window.x / display.Window.x, window.y / display.Window.y);
            inWindow = fraction.x >= 0f && fraction.x < 1f && fraction.y >= 0f && fraction.y < 1f;
        }
        return desktop;
    }
}
