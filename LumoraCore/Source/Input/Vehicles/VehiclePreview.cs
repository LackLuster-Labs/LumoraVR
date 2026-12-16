// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Lumora.Core.Input.Actions;
using Lumora.Core.Math;

namespace Lumora.Core.Input.Vehicles;

// reads the hardware on its own copies of the flying and driving actions for the page that sets them up. the
// open dash has the keys and half the pad to itself and nothing may fly while settings are up, so the real
// actions are left alone - xlinka
public sealed class VehiclePreview
{
    private readonly InputBindingMap _map;
    private readonly Dictionary<InputAction, InputAction> _shadows = new();

    public VehiclePreview(InputBindingMap map)
    {
        _map = map;
        foreach (var set in map.Vehicles.Sets)
        {
            foreach (var action in set.Actions)
                _shadows[action] = ShadowOf(action);
        }
    }

    private static InputAction ShadowOf(InputAction action) => action switch
    {
        LevelAction => new LevelAction(action.Name, action.LabelText),
        AnalogAction analog => new AnalogAction(action.Name, action.LabelText) { OneWay = analog.OneWay, GripIsButton = analog.GripIsButton },
        Analog2DAction => new Analog2DAction(action.Name, action.LabelText),
        _ => new DigitalAction(action.Name, action.LabelText),
    };

    // only reads bindings of these devices, so a key cant move the page about the wheel
    public void Step(float deltaTime, InputDeviceKind[] devices)
    {
        foreach (var pair in _shadows)
        {
            var bindings = pair.Key.Bindings;
            pair.Value.Begin();
            for (int i = 0; i < bindings.Count; i++)
            {
                if (Array.IndexOf(devices, bindings[i].Control.Device) >= 0 && _map.ReaderOf(bindings[i]) is { } source)
                    pair.Value.Accumulate(bindings[i], source);
            }
            pair.Value.Finish(deltaTime);
        }
    }

    // a button is 1 while it is down
    public float2 ValueOf(InputAction action) => _shadows.TryGetValue(action, out var shadow) ? shadow switch
    {
        LevelAction level => new float2(level.Value, 0f),
        AnalogAction analog => new float2(analog.Value, 0f),
        Analog2DAction both => both.Value,
        DigitalAction { Held: true } => new float2(1f, 0f),
        _ => float2.Zero,
    } : float2.Zero;
}
