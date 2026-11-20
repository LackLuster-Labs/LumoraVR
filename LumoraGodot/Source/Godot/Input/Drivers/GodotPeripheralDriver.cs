// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Godot;
using Lumora.Core.Input;
using LumoraLogger = Lumora.Core.Logging.Logger;

namespace Lumora.Source.Godot.Input.Drivers;

public sealed class GodotPeripheralDriver : IInputDriver
{
    private static readonly StringName RawStateMethod = "get_joy_raw_state";
    private readonly List<PeripheralSample> _samples = new();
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
                _samples.Add(ReadSample(raw));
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

    private static PeripheralSample ReadSample(global::Godot.Collections.Dictionary raw)
        => new(raw["instance_id"].AsInt64(), raw["name"].AsString(), raw["guid"].AsString(),
            (PeripheralKind)raw["type"].AsInt32(), raw["axes"].AsFloat32Array(),
            raw["buttons"].AsByteArray(), raw["hats"].AsByteArray());
}
