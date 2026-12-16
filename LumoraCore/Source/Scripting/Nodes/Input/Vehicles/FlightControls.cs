// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Math;
using Lumora.Script;

namespace Lumora.Core.Scripting;

[Node("Input/Vehicles/Flight Controls", Capability.Input,
    Description = "Everything the person here flies with, by name. Roll, pitch and yaw are -1 to 1: right, nose up and right are positive. Throttle and brake are 0 to 1, the throttle stays where it was left. Look is the hat, and fire, secondFire, gear and flaps are on while held. A flight stick, a separate throttle and pedals, a gamepad, VR controllers and the keyboard all fill the same ones, each person sets theirs up in Settings, Controls. Device says what they are using: stick, wheel, gamepad, keys or VR, and is empty while nobody here is at the controls. Reads this machine's, so in a flow on the host, the host's: On Local Frame runs on the pilot's own machine, and that one should move the plane. Wire Seat to read only while the person here sits in the seat on that slot, unwired reads whoever has this world in front.",
    Keywords = "HOTAS, HOSAS, joystick, flight stick, plane, aircraft, helicopter, spaceship, aileron, elevator, rudder, hat, cockpit")]
public sealed class FlightControls : ReadNode
{
    [return: Port("roll")]
    public static float Run(ScriptContext ctx, out float pitch, out float yaw, out float throttle, out float brake, out float2 look,
        out bool fire, out bool secondFire, out bool gear, out bool flaps, out string device, [TellsUnwired] Slot? seat = null)
    {
        var flying = ScriptVehicles.Flying(ctx, seat);
        pitch = flying?.Pitch.Value ?? 0f;
        yaw = flying?.Yaw.Value ?? 0f;
        throttle = flying?.Throttle.Value ?? 0f;
        brake = flying?.Brake.Value ?? 0f;
        look = flying?.Look.Value ?? float2.Zero;
        fire = flying?.Fire.Held == true;
        secondFire = flying?.SecondFire.Held == true;
        gear = flying?.Gear.Held == true;
        flaps = flying?.Flaps.Held == true;
        device = ScriptVehicles.DeviceWord(flying?.Set);
        return flying?.Roll.Value ?? 0f;
    }
}
