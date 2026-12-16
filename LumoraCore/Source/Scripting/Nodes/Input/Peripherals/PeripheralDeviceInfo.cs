// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Script;

namespace Lumora.Core.Scripting;

[Node("Input/Peripherals/Device", Capability.Input, Hidden = true,
    Description = "Retired: use Flight Controls or Driving Controls, their device says what the person flies or drives with. The device name, model GUID, kind and number of raw axes, buttons and hats. Device comes from Devices or Find Device. GUID describes a model, not an individual unit. Reads this machine's peripherals in the focused world.",
    Keywords = "HOTAS, HOSAS, joystick, flight stick, throttle, steering wheel, pedals")]
public sealed class PeripheralDeviceInfo : ReadNode
{
    [return: Port("connected")]
    public static bool Run(ScriptContext ctx, out string name, out string guid, out string kind,
        out int axes, out int buttons, out int hats, int device = -1)
    {
        var state = ScriptInput.Of(ctx)?.Peripherals.Get(device);
        bool connected = state?.Connected == true;
        name = connected ? state!.Name : string.Empty;
        guid = connected ? state!.Guid : string.Empty;
        kind = connected ? state!.Kind.ToString() : string.Empty;
        axes = connected ? state!.AxisCount : 0;
        buttons = connected ? state!.ButtonCount : 0;
        hats = connected ? state!.HatCount : 0;
        return connected;
    }
}
