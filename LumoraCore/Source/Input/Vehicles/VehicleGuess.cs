// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Lumora.Core.Input.Actions;

namespace Lumora.Core.Input.Vehicles;

// guesses which control is which until one is set, so a common stick or wheel works when plugged in. axes come
// in the order the system lists them, x y z then three rotations then sliders with missing ones left out. the
// first is always left and right and the second forward and back, the rest depends on the kind of device - xlinka
internal sealed class VehicleGuess
{
    // covers the rest wobble of a worn stick and of a pedal
    internal const float StickDeadzone = 0.05f;
    internal const float PedalDeadzone = 0.03f;

    private const int Logitech = 0x046d;
    private const int Thrustmaster = 0x044f;
    private const int Saitek = 0x0738;
    private const int X56Stick = 0x2221;
    private const int X56Throttle = 0xa221;

    private readonly Dictionary<InputAction, List<InputBinding>> _guessed = new();
    private readonly InputBindingMap _map;

    private VehicleGuess(InputBindingMap map) => _map = map;

    public static Dictionary<InputAction, List<InputBinding>> For(InputBindingMap map, IReadOnlyList<VehicleDevice> devices)
    {
        var guess = new VehicleGuess(map);
        guess.Fly(devices);
        guess.Drive(devices);
        return guess._guessed;
    }

    private void Fly(IReadOnlyList<VehicleDevice> devices)
    {
        var flying = _map.Flying;
        var stick = MainStick(devices);
        var throttle = First(devices, VehicleDeviceKind.Throttle);
        var rudder = FirstPedals(devices, rudder: true);

        if (stick != null)
        {
            Turn(flying.Roll, stick, 0);
            Turn(flying.Pitch, stick, 1);
            Press(flying.Fire, stick, 0);
            Press(flying.SecondFire, stick, 1);
            if (stick.State.HatCount > 0)
                Add(flying.Look, new PeripheralControl(stick.Key, PeripheralPart.Hat, 0), 0f);
            for (int i = 0; i < VehicleButtonActions.Count; i++)
                Press(_map.VehicleButtons.Buttons[i], stick, i + 2);
        }

        var (twist, lever) = stick == null ? (-1, -1) : StickExtras(stick);
        if (rudder != null)
        {
            int axes = rudder.State.AxisCount;
            Turn(flying.Yaw, rudder, axes - 1);
            // toe brakes, both count and the harder one wins
            if (axes >= 3)
            {
                Pedal(flying.Brake, rudder, 0);
                Pedal(flying.Brake, rudder, 1);
            }
        }
        else if (twist >= 0)
            Turn(flying.Yaw, stick!, twist);

        if (throttle != null)
            Lever(flying.Throttle, throttle, ThrottleAxis(throttle));
        else if (lever >= 0)
            Lever(flying.Throttle, stick!, lever);
    }

    private void Drive(IReadOnlyList<VehicleDevice> devices)
    {
        var driving = _map.Driving;
        var wheel = First(devices, VehicleDeviceKind.Wheel);
        var pedals = FirstPedals(devices, rudder: false);
        if (wheel != null)
        {
            Turn(driving.Steering, wheel, 0);
            var (vendor, product) = VehicleHardware.Model(wheel.State.Guid);
            if (pedals == null)
            {
                var (gas, brake, clutch) = WheelPedals(vendor, product);
                Pedal(driving.Accelerator, wheel, gas);
                Pedal(driving.Brake, wheel, brake);
                Pedal(driving.Clutch, wheel, clutch);
            }
            // gear paddles, only for makers that keep them on the same buttons. the rest differ from rim to rim
            if (vendor == Logitech)
            {
                Press(driving.GearUp, wheel, 4);
                Press(driving.GearDown, wheel, 5);
            }
            else if (vendor == Thrustmaster)
            {
                Press(driving.GearUp, wheel, 1);
                Press(driving.GearDown, wheel, 0);
            }
        }
        if (pedals != null)
        {
            Pedal(driving.Accelerator, pedals, 0);
            Pedal(driving.Brake, pedals, 1);
            Pedal(driving.Clutch, pedals, 2);
        }
        if (wheel != null || MainStick(devices) is not { } stick)
            return;

        // no wheel plugged in so a stick drives, push is gas and pull is brake
        Turn(driving.Steering, stick, 0);
        if (stick.State.AxisCount > 1)
        {
            Add(driving.Accelerator, new PeripheralControl(stick.Key, PeripheralPart.Minus, 1), StickDeadzone);
            Add(driving.Brake, new PeripheralControl(stick.Key, PeripheralPart.Plus, 1), StickDeadzone);
        }
        Press(driving.Handbrake, stick, 0);
        Press(driving.Horn, stick, 1);
    }

    // twist and lever on the stick itself, -1 for none
    private static (int Twist, int Lever) StickExtras(VehicleDevice stick)
    {
        var state = stick.State;
        if (VehicleHardware.Model(state.Guid) == (Saitek, X56Stick))
            return (4, -1);
        switch (state.AxisCount)
        {
            case < 3:
                return (-1, -1);
            case 3:
                // one more axis. a twist rests in the middle, a lever wherever it was left
                return MathF.Abs(state.AxisFirst(2)) > 0.5f ? (-1, 2) : (2, -1);
            case 4:
                // usually twist then slider, the rest positions say when its the other way round
                return MathF.Abs(state.AxisFirst(2)) > 0.5f && MathF.Abs(state.AxisFirst(3)) < 0.1f ? (3, 2) : (2, 3);
            case 5:
                return (3, 2);
            default:
                return (5, 2);
        }
    }

    // most throttles list a thumb stick first and the lever third, the X56 and small ones have the lever first
    private static int ThrottleAxis(VehicleDevice throttle)
        => VehicleHardware.Model(throttle.State.Guid) == (Saitek, X56Throttle) || throttle.State.AxisCount < 3 ? 0 : 2;

    private static (int Gas, int Brake, int Clutch) WheelPedals(int vendor, int product)
    {
        if (vendor == Thrustmaster)
            return (2, 1, 3);
        // outside Windows these wheels list the pedals in another order, except the console models named here
        if (vendor == Logitech && !OperatingSystem.IsWindows() && product is not (0xc261 or 0xc262 or 0xc26d or 0xc26e))
            return (2, 3, 1);
        return (1, 2, 3);
    }

    // with a stick for each hand the right one flies, if the name says which it is
    private static VehicleDevice? MainStick(IReadOnlyList<VehicleDevice> devices)
    {
        VehicleDevice? first = null;
        foreach (var device in devices)
        {
            if (device.Kind != VehicleDeviceKind.Stick || device.State.AxisCount < 2)
                continue;
            if (device.Name.Contains("right", StringComparison.OrdinalIgnoreCase) || device.Name.Contains("R-VPC", StringComparison.OrdinalIgnoreCase))
                return device;
            first ??= device;
        }
        return first;
    }

    private static VehicleDevice? First(IReadOnlyList<VehicleDevice> devices, VehicleDeviceKind kind)
    {
        foreach (var device in devices)
        {
            if (device.Kind == kind)
                return device;
        }
        return null;
    }

    private static VehicleDevice? FirstPedals(IReadOnlyList<VehicleDevice> devices, bool rudder)
    {
        foreach (var device in devices)
        {
            if (device.Kind == VehicleDeviceKind.Pedals && VehicleHardware.IsRudder(device.Name) == rudder)
                return device;
        }
        return null;
    }

    private void Turn(InputAction action, VehicleDevice device, int axis)
    {
        if ((uint)axis < (uint)device.State.AxisCount)
            Add(action, new PeripheralControl(device.Key, PeripheralPart.Axis, axis), StickDeadzone);
    }

    // nearly every lever reads low when pushed forward, thats why Fall
    private void Lever(InputAction action, VehicleDevice device, int axis)
    {
        if ((uint)axis < (uint)device.State.AxisCount)
            Add(action, new PeripheralControl(device.Key, PeripheralPart.Fall, axis), PedalDeadzone);
    }

    // a pedal rests at the end it reported first, high when it hasnt reported yet
    private void Pedal(InputAction action, VehicleDevice device, int axis)
    {
        if ((uint)axis < (uint)device.State.AxisCount)
            Add(action, new PeripheralControl(device.Key, device.State.AxisFirst(axis) < -0.5f ? PeripheralPart.Rise : PeripheralPart.Fall, axis), PedalDeadzone);
    }

    private void Press(InputAction action, VehicleDevice device, int button)
    {
        if ((uint)button < (uint)device.State.ButtonCount)
            Add(action, new PeripheralControl(device.Key, PeripheralPart.Button, button), 0f);
    }

    private void Add(InputAction action, in PeripheralControl control, float deadzone)
    {
        if (!_guessed.TryGetValue(action, out var list))
            _guessed.Add(action, list = new List<InputBinding>());
        list.Add(new InputBinding(control.Ref, deadzone: deadzone) { IsGuess = true });
    }
}
