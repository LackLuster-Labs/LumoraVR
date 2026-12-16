// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Script;

namespace Lumora.Core.Scripting;

[Node("Input/Peripherals/Button", Capability.Input, Hidden = true,
    Description = "Retired: use Vehicle Button, or the named buttons on Flight Controls and Driving Controls. A zero-based hardware button on this machine: Held, and whether it was Pressed or Released this input pass. Valid is off for a missing device or button. Disconnecting releases held buttons for one pass. Reads only in the focused world.",
    Keywords = "HOTAS, HOSAS, joystick, flight stick, throttle, switches, horn")]
public sealed class PeripheralButton : ReadNode
{
    [return: Port("held")]
    public static bool Run(ScriptContext ctx, out bool pressed, out bool released, out bool valid, int device = -1, int button = 0)
    {
        bool held = false;
        pressed = released = false;
        valid = ScriptInput.Of(ctx)?.Peripherals.Get(device)?.TryButton(button, out held, out pressed, out released) == true;
        return held;
    }
}
