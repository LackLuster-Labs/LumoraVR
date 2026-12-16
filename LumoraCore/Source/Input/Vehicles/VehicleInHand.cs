// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Collections.Generic;
using Lumora.Core.Input.Actions;
using Lumora.Core.Math;

namespace Lumora.Core.Input.Vehicles;

public sealed class VehicleInHand
{
    private const float Used = 0.2f;

    private readonly InputInterface _input;
    private readonly InputBindingMap _map;
    private readonly VehicleSetup _setup;
    private readonly Dictionary<InputBinding, float2> _was = new(ReferenceEqualityComparer.Instance);
    private int _version = -1;

    // None till something moved
    private InputDeviceKind _last;
    private VehicleDeviceKind _lastGear;

    internal VehicleInHand(InputInterface input, InputBindingMap map, VehicleSetup setup)
    {
        _input = input;
        _map = map;
        _setup = setup;
    }

    // runs after the sets were read. only a control that changed counts, or a lever left half way would win forever
    internal void Step()
    {
        if (_version != _setup.Version)
        {
            _version = _setup.Version;
            _was.Clear();
        }
        for (int i = 0; i < _setup.Sets.Count; i++)
        {
            var set = _setup.Sets[i];
            if (!set.IsLive)
                continue;
            for (int a = 0; a < set.Actions.Count; a++)
            {
                var action = set.Actions[a];
                for (int b = 0; b < action.Bindings.Count; b++)
                    Look(action, action.Bindings[b]);
            }
        }
    }

    private void Look(InputAction action, InputBinding binding)
    {
        if (_map.Resolve(binding.Control) is not { IsAvailable: true } source)
            return;
        var now = InputControlCatalog.IsVectorControl(binding.Control) ? source.ReadAnalog2D(binding.Control)
            : new float2(source.ReadDigital(binding.Control) ? 1f : source.ReadAnalog(binding.Control), 0f);
        if (!_was.TryGetValue(binding, out var was))
        {
            _was[binding] = now;
            return;
        }
        if ((now - was).Length < Used)
            return;
        _was[binding] = now;
        if (now.Length < Used || !_map.ModifiersHeld(binding) || !Counts(action))
            return;
        _last = Family(binding.Control.Device);
        if (_last == InputDeviceKind.Peripheral)
            _lastGear = DeviceOf(binding)?.Kind ?? VehicleDeviceKind.Other;
    }

    // only counts when the action itself saw it, keys typed in the dash never do
    private static bool Counts(InputAction action) => action switch
    {
        DigitalAction digital => digital.Held,
        AnalogAction analog => analog.Value != 0f,
        Analog2DAction both => both.Value != float2.Zero,
        _ => true,
    };

    private static InputDeviceKind Family(InputDeviceKind device) => device == InputDeviceKind.Mouse ? InputDeviceKind.Keyboard : device;

    private VehicleDevice? DeviceOf(InputBinding binding) => _setup.Devices.Find(PeripheralControl.Of(binding.Control).Device);

    private bool Reachable(InputBinding binding)
        => _map.IsDeviceAvailable(binding.Control.Device)
            && (binding.Control.Device != InputDeviceKind.Peripheral || DeviceOf(binding) != null);

    public InputDeviceKind Device(InputActionSet set)
    {
        if (_last != InputDeviceKind.None && _map.IsDeviceAvailable(_last))
            return _last;
        for (int i = 0; i < set.Actions.Count; i++)
        {
            if (_setup.GearOn(set.Actions[i]) is { } gear && DeviceOf(gear) != null)
                return InputDeviceKind.Peripheral;
        }
        if (_input.IsVRActive)
            return InputDeviceKind.VRController;
        return _map.HintDevice == InputDeviceKind.Gamepad && _map.IsDeviceAvailable(InputDeviceKind.Gamepad)
            ? InputDeviceKind.Gamepad : InputDeviceKind.Keyboard;
    }

    // for a graph to compare with, so these never follow the language
    public string Word(InputActionSet set) => Device(set) switch
    {
        InputDeviceKind.Peripheral => OnWheel(set) ? "wheel" : "stick",
        InputDeviceKind.VRController => "VR",
        InputDeviceKind.Gamepad => "gamepad",
        _ => "keys",
    };

    // pedals dont say which it is, so a plugged in wheel decides
    private bool OnWheel(InputActionSet set)
    {
        if (_last == InputDeviceKind.Peripheral && _lastGear is VehicleDeviceKind.Wheel or VehicleDeviceKind.Stick or VehicleDeviceKind.Throttle)
            return _lastGear == VehicleDeviceKind.Wheel;
        if (!ReferenceEquals(set, _map.Driving.Set))
            return false;
        for (int i = 0; i < _setup.Devices.All.Count; i++)
        {
            if (_setup.Devices.All[i].Kind == VehicleDeviceKind.Wheel)
                return true;
        }
        return false;
    }

    // in the words printed on the hardware and in the user's language, empty while nothing plugged in does it
    public string PressName(InputAction action)
    {
        var device = Device(action.Set);
        InputBinding? first = null;
        for (int i = 0; i < action.Bindings.Count; i++)
        {
            var binding = action.Bindings[i];
            if (!Reachable(binding))
                continue;
            if (Family(binding.Control.Device) == device)
                return Words(binding);
            first ??= binding;
        }
        return first == null ? string.Empty : Words(first);
    }

    private string Words(InputBinding binding)
    {
        if (binding.Control.Device == InputDeviceKind.Gamepad)
            return InputHints.PadName(binding.Control.Control, InputHints.FamilyOf(_input.Gamepad?.DeviceName));
        if (binding.Control.Device != InputDeviceKind.Peripheral || _setup.Devices.All.Count < 2)
            return binding.Describe();
        return binding.Describe() + ", " + _setup.NameOf(PeripheralControl.Of(binding.Control).Device);
    }
}
