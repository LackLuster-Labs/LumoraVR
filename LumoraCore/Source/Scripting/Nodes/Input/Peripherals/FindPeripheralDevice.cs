// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Script;

namespace Lumora.Core.Scripting;

[Node("Input/Peripherals/Find Device", Capability.Input, Hidden = true,
    Description = "Retired: use Flight Controls or Driving Controls, they find the stick or the wheel themselves. Finds a connected device on this machine by part of its name and/or its model GUID. Index selects the zero-based match, useful for two identical sticks. Empty filters match all devices. Returns -1 if absent. Re-evaluate after reconnecting; connection order can change.",
    Keywords = "HOTAS, HOSAS, joystick, flight stick, throttle, steering wheel, pedals")]
public sealed class FindPeripheralDevice : ReadNode
{
    [return: Port("device")]
    public static int Run(ScriptContext ctx, string? name = null, string? guid = null, int index = 0)
        => ScriptInput.Of(ctx)?.Peripherals.Find(name, guid, index) ?? -1;
}
