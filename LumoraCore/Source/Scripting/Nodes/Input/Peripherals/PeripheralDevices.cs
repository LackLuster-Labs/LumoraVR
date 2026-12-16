// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Script;

namespace Lumora.Core.Scripting;

[Node("Input/Peripherals/Devices", Capability.Input, Hidden = true,
    Description = "Retired: use Flight Controls or Driving Controls, they find the stick or the wheel themselves. Connected peripheral IDs on this machine. Includes flight sticks, throttles, pedals, wheels and gamepads. IDs last for one connection; use Find Device to resolve a saved choice. Supported is false when the engine lacks raw peripheral input. Reads only in the focused world.",
    Keywords = "HOTAS, HOSAS, joystick, flight stick, throttle, steering wheel, rudder, pedals")]
public sealed class PeripheralDevices : ReadNode
{
    [return: Port("devices")]
    public static ScriptList<int> Run(ScriptContext ctx, out int count, out bool supported)
    {
        var input = ScriptInput.Of(ctx)?.Peripherals;
        supported = input?.Supported == true;
        var devices = input?.DeviceIds ?? System.Array.Empty<int>();
        count = devices.Length;
        var list = new ScriptList<int>(ctx.Collections);
        foreach (int device in devices) list.Add(device);
        return list;
    }
}
