// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Core.Input.Vehicles;

// Key is what a saved control names it by, the same after a replug or a restart
public sealed class VehicleDevice
{
    public string Key { get; }
    public string Name { get; }
    public VehicleDeviceKind Kind { get; }
    public PeripheralState State { get; internal set; }

    // set when two identical devices without a serial are plugged in, only the order tells them apart
    public VehicleDevice? Twin { get; internal set; }

    internal VehicleDevice(string key, string name, VehicleDeviceKind kind, PeripheralState state)
    {
        Key = key;
        Name = name;
        Kind = kind;
        State = state;
    }
}
