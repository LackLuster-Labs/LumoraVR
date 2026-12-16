// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Input.Vehicles;
using Lumora.Core.Math;

namespace Lumora.Core.Input.Actions;

// a control on a device that isnt plugged in reads as untouched
public sealed class PeripheralSource : IInputSource
{
    private readonly VehicleDevices _devices;

    public InputDeviceKind Kind => InputDeviceKind.Peripheral;
    public bool IsAvailable => _devices.Any;

    internal PeripheralSource(VehicleDevices devices) => _devices = devices;

    public bool IsLever(in ControlRef control) => PeripheralControl.Of(control).IsLever;

    public bool TryRead(in ControlRef control, out float value) => TryRead(PeripheralControl.Of(control), out value);

    // a guessed binding only counts once its axis has moved, some non sticks report axes stuck at one end
    public bool HasMoved(in ControlRef control)
    {
        var at = PeripheralControl.Of(control);
        return !at.IsAxis || _devices.StateOf(at.Device)?.AxisTravel(at.Index) >= 0.1f;
    }

    internal bool TryRead(in PeripheralControl control, out float value)
    {
        value = 0f;
        if (!control.IsValid || _devices.StateOf(control.Device) is not { } state)
            return false;
        if (control.Part == PeripheralPart.Button)
        {
            if (!state.TryButton(control.Index, out bool held, out _, out _))
                return false;
            value = held ? 1f : 0f;
            return true;
        }
        if (control.IsHat)
        {
            if (!state.TryHat(control.Index, out var push, out _))
                return false;
            value = control.Part switch
            {
                PeripheralPart.HatUp => push.y > 0f ? 1f : 0f,
                PeripheralPart.HatDown => push.y < 0f ? 1f : 0f,
                PeripheralPart.HatRight => push.x > 0f ? 1f : 0f,
                PeripheralPart.HatLeft => push.x < 0f ? 1f : 0f,
                _ => push.Length,
            };
            return true;
        }
        // an axis that never reported reads a flat 0, which is half way down on a pedal
        if (!state.AxisReported(control.Index) || !state.TryAxis(control.Index, out float raw))
            return false;
        value = control.Part switch
        {
            PeripheralPart.Rise => (raw + 1f) * 0.5f,
            PeripheralPart.Fall => (1f - raw) * 0.5f,
            PeripheralPart.Plus => System.Math.Max(raw, 0f),
            PeripheralPart.Minus => System.Math.Max(-raw, 0f),
            _ => raw,
        };
        return true;
    }

    public bool ReadDigital(in ControlRef control)
    {
        var at = PeripheralControl.Of(control);
        return !at.IsAxis && TryRead(at, out float value) && value > 0f;
    }

    public float ReadAnalog(in ControlRef control) => TryRead(PeripheralControl.Of(control), out float value) ? value : 0f;

    public float2 ReadAnalog2D(in ControlRef control)
    {
        var at = PeripheralControl.Of(control);
        return at.Part == PeripheralPart.Hat && _devices.StateOf(at.Device) is { } state && state.TryHat(at.Index, out var push, out _)
            ? push : float2.Zero;
    }

    // VehicleLearner does the capture for these, it has to watch every device from where it rests
    public bool TryCaptureControl(out ControlRef control)
    {
        control = default;
        return false;
    }
}
