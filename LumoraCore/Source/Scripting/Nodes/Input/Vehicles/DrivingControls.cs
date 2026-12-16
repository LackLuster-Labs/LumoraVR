// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Script;

namespace Lumora.Core.Scripting;

[Node("Input/Vehicles/Driving Controls", Capability.Input,
    Description = "Everything the person here drives with, by name. Steering is -1 to 1, right is positive. Accelerator, brake and clutch are 0 to 1, how far down each pedal is, and handbrake, gearUp, gearDown and horn are on while held. A wheel and pedals, a gamepad, VR controllers, a flight stick and the keyboard all fill the same ones, each person sets theirs up in Settings, Controls. Device says what they are using: wheel, stick, gamepad, keys or VR, and is empty while nobody here is at the controls. Reads this machine's, so in a flow on the host, the host's: On Local Frame runs on the driver's own machine, and that one should move the car. Wire Seat to read only while the person here sits in the seat on that slot, unwired reads whoever has this world in front.",
    Keywords = "steering wheel, pedals, car, racing, gas, throttle, shifter, paddles, gearbox, kart")]
public sealed class DrivingControls : ReadNode
{
    [return: Port("steering")]
    public static float Run(ScriptContext ctx, out float accelerator, out float brake, out float clutch, out bool handbrake,
        out bool gearUp, out bool gearDown, out bool horn, out string device, [TellsUnwired] Slot? seat = null)
    {
        var driving = ScriptVehicles.Driving(ctx, seat);
        accelerator = driving?.Accelerator.Value ?? 0f;
        brake = driving?.Brake.Value ?? 0f;
        clutch = driving?.Clutch.Value ?? 0f;
        handbrake = driving?.Handbrake.Held == true;
        gearUp = driving?.GearUp.Held == true;
        gearDown = driving?.GearDown.Held == true;
        horn = driving?.Horn.Held == true;
        device = ScriptVehicles.DeviceWord(driving?.Set);
        return driving?.Steering.Value ?? 0f;
    }
}
