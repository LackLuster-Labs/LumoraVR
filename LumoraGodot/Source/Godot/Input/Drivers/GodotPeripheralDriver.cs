// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Godot;
using Lumora.Core.Input;
using Lumora.Core.Input.Vehicles;
using LumoraLogger = Lumora.Core.Logging.Logger;

namespace Lumora.Source.Godot.Input.Drivers;

public sealed class GodotPeripheralDriver : IInputDriver
{
    private static readonly StringName RawStateMethod = "get_joy_raw_state";
    private readonly List<PeripheralSample> _samples = new();
    private readonly Dictionary<long, string> _serials = new();
    private PeripheralInput? _peripherals;
    private bool _failed;
    public int UpdateOrder => 0;

    public void RegisterInputs(InputInterface inputInterface)
    {
        _peripherals = inputInterface.Peripherals;
        _peripherals.Supported = global::Godot.Input.Singleton.HasMethod(RawStateMethod);
        if (!_peripherals.Supported)
            LumoraLogger.Warn("Peripheral inputs need a Godot build with the peripheral-input patch.");
    }

    public void UpdateInputs(float deltaTime)
    {
        if (_peripherals?.Supported != true) return;
        _samples.Clear();
        try
        {
            foreach (int slot in global::Godot.Input.GetConnectedJoypads())
            {
                using var raw = global::Godot.Input.Singleton.Call(RawStateMethod, slot).AsGodotDictionary();
                if (raw.Count == 0) continue;
                _samples.Add(ReadSample(raw, slot));
            }
            _failed = false;
        }
        catch (Exception ex)
        {
            _samples.Clear();
            if (!_failed) LumoraLogger.Warn($"Peripheral input read failed: {ex.Message}");
            _failed = true;
        }
        _peripherals.Publish(_samples);
    }

    private PeripheralSample ReadSample(global::Godot.Collections.Dictionary raw, int slot)
    {
        long id = raw["instance_id"].AsInt64();
        return new(id, raw["name"].AsString(), raw["guid"].AsString(),
            (PeripheralKind)raw["type"].AsInt32(), raw["axes"].AsFloat32Array(),
            raw["buttons"].AsByteArray(), raw["hats"].AsByteArray(), SerialOf(id, slot));
    }

    // the one thing that tells two of the same stick apart after a restart, few of them have it. asked once a connection
    private string SerialOf(long id, int slot)
    {
        if (_serials.TryGetValue(id, out var known))
            return known;
        using var info = global::Godot.Input.GetJoyInfo(slot);
        string serial = info.TryGetValue("serial_number", out var number) ? number.AsString() : string.Empty;
        _serials[id] = serial;
        return serial;
    }

    // pad drivers ask this before taking a slot, null while the slot hasnt reported anything yet
    internal static bool? IsVehicleGear(int slot)
    {
        if (!global::Godot.Input.Singleton.HasMethod(RawStateMethod))
            return false;
        using var raw = global::Godot.Input.Singleton.Call(RawStateMethod, slot).AsGodotDictionary();
        return raw.Count == 0 ? null
            : VehicleHardware.IsVehicleGear((PeripheralKind)raw["type"].AsInt32(), raw["name"].AsString(), raw["guid"].AsString());
    }
}
