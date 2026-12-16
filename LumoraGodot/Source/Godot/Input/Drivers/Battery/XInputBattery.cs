// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Runtime.InteropServices;
using Lumora.Core.Input.Worn;

namespace Lumora.Source.Godot.Input.Drivers;

// Windows knows four steps for a wireless pad and no percentage. asking about a slot can take a while, never on the frame
internal static class XInputBattery
{
    private const byte GamepadDevice = 0;
    private const byte Alkaline = 2, NiMh = 3;

    [StructLayout(LayoutKind.Sequential)]
    private struct Information
    {
        public byte Type;
        public byte Level;
    }

    [DllImport("xinput1_4.dll")]
    private static extern uint XInputGetBatteryInformation(uint slot, byte device, out Information battery);

    public static BatteryState Read(int slot)
    {
        try
        {
            if (slot is < 0 or > 3 || XInputGetBatteryInformation((uint)slot, GamepadDevice, out var battery) != 0)
                return BatteryState.Unknown;
            // a wired pad has no battery, an unknown type has one it cant read
            if (battery.Type is not (Alkaline or NiMh))
                return BatteryState.Unknown;
            return BatteryState.Of(battery.Level switch
            {
                0 => BatteryStep.Empty,
                1 => BatteryStep.Low,
                2 => BatteryStep.Medium,
                3 => BatteryStep.Full,
                _ => BatteryStep.Unknown,
            });
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException)
        {
            return BatteryState.Unknown;
        }
    }
}
