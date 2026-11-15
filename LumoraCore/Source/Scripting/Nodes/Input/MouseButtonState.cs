// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Script;

namespace Lumora.Core.Scripting;

// a remote user's button runs on this machine's frames, a click that came and went between two of them reads pressed
// and released at once
[Node("Input/Mouse/Mouse Button", Capability.Input,
    Description = "A mouse button: 0 left, 1 right, 2 middle. User unwired reads this machine's, so in a flow on the host, the host's. Wire User to read that person's from any machine.",
    Keywords = "click, left click, right click, middle click")]
public sealed class MouseButtonState : ReadNode
{
    [return: Port("held")]
    public static bool Run(ScriptContext ctx, out bool pressed, out bool released, int button = 0, [TellsUnwired] User? user = null)
    {
        pressed = false;
        released = false;
        if (!ScriptMouse.Here(ctx, user, out var feed))
            return feed?.Button(button, out pressed, out released) ?? false;
        var mouse = ScriptInput.Of(ctx)?.Mouse;
        var digital = button switch
        {
            0 => mouse?.LeftButton,
            1 => mouse?.RightButton,
            2 => mouse?.MiddleButton,
            _ => null,
        };
        if (digital == null)
            return false;
        pressed = digital.Pressed;
        released = digital.Released;
        return digital.Held;
    }
}
