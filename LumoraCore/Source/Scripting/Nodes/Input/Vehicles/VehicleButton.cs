// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Script;

namespace Lumora.Core.Scripting;

[Node("Input/Vehicles/Vehicle Button", Capability.Input,
    Description = "One of twelve spare buttons for whatever this vehicle has, a canopy, the lights, a radio: held, and whether it went down or up this frame. Number is 1 to 12. Each person picks what presses them in Settings, Controls, and name is what that is for the person here in words, Button 5 or L Alt + 1, so a cockpit can show it, empty when they have nothing on it. Reads this machine's, so in a flow on the host, the host's. Wire Seat to read only while the person here sits in the seat on that slot, unwired reads whoever has this world in front.",
    Keywords = "switch, toggle, cockpit, HOTAS, joystick button, wheel button, canopy, lights")]
public sealed class VehicleButton : ReadNode
{
    [return: Port("held")]
    public static bool Run(ScriptContext ctx, out bool pressed, out bool released, out string name, int number = 1, [TellsUnwired] Slot? seat = null)
    {
        var button = ScriptVehicles.Button(ctx, seat, number);
        pressed = button?.Pressed == true;
        released = button?.Released == true;
        name = ScriptVehicles.ButtonName(ctx, number);
        return button?.Held == true;
    }
}
