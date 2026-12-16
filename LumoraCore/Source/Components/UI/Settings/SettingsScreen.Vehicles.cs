// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Helio.UI.Listing;
using Lumora.Core.Input;
using Lumora.Core.Input.Actions;
using Lumora.Core.Input.Vehicles;
using Lumora.Core.Localization;
using Lumora.Core.Math;

namespace Lumora.Core.Components.UI;

// flight sticks, throttles, pedals and wheels only. keys, pads and headset controllers have pages elsewhere - xlinka
public sealed partial class SettingsScreen
{
    private const string VehiclePath = "controls.vehicles";
    private const string KindVehicleDevice = "vehicledevice";
    private const string KindVehicleControl = "vehiclecontrol";
    private const string VehicleDeviceKey = "vehicles.device.";

    private static readonly LocaleText VehicleTitle = "Settings.Controls.Vehicles".AsLocale("Flight Sticks & Wheels");

    private const int ChipSet = 0;
    private const int ChipInvert = 1;
    private const int ChipThird = 2;

    private static readonly float[] DeadzoneSteps = { 0f, 0.02f, 0.05f, 0.1f, 0.15f, 0.2f, 0.3f };

    private static readonly InputDeviceKind[] GearDevices = { InputDeviceKind.Peripheral };

    private readonly List<IVehicleLiveRow> _vehicleLive = new();
    private readonly List<ListingItem> _vehicleDeviceRows = new();
    private readonly List<InputAction> _vehicleAlso = new();
    private VehiclePreview? _vehiclePreview;
    private int _vehicleDeviceVersion = -1;
    private int _vehicleVersion = -1;

    internal void AddVehicleLive(IVehicleLiveRow row) => _vehicleLive.Add(row);

    private static string DescribeGearIn()
    {
        if (BindingMap?.Vehicles.Devices is not { Any: true } gear)
            return NothingIn.Resolve();
        var names = new List<string>(gear.All.Count);
        foreach (var device in gear.All)
            names.Add(device.Name);
        return string.Join(", ", names);
    }

    private void BuildVehicles()
    {
        var map = BindingMap;
        if (map == null)
            return;
        _vehiclePreview = new VehiclePreview(map);
        _vehicleDeviceVersion = -1;
        _vehicleDeviceRows.Clear();

        VehicleRow(new ListingHeader("vehicles.h.plugged", "Settings.Vehicles.Section.Plugged".AsLocale("Plugged in")), 10);
        BuildVehicleDevices();

        if (!map.Vehicles.Devices.Supported)
            return;
        long order = 200;
        AddVehicleSet("Flying", BindList.NameOf(map.Flying.Set), map.Flying.Set, ref order);
        AddVehicleSet("Driving", BindList.NameOf(map.Driving.Set), map.Driving.Set, ref order);
        AddVehicleSet("Buttons", BindList.NameOf(map.VehicleButtons.Set), map.VehicleButtons.Set, ref order);
        VehicleRow(new ListingAction("vehicles.over", "Settings.Vehicles.StartOver".AsLocale("Forget everything set up here"))
        {
            ButtonLabel = "Settings.Vehicles.StartOver.Button".AsLocale("Start over"),
            Invoke = AskForgetVehicles,
            Destructive = true,
        }, order);
    }

    private T VehicleRow<T>(T item, long order) where T : ListingItem
    {
        item.Order = order;
        return _entries.Add(VehiclePath, item);
    }

    private void AddVehicleSet(string id, in LocaleText label, InputActionSet set, ref long order)
    {
        VehicleRow(new ListingHeader("vehicles.h." + id, label), order++);
        foreach (var action in set.Actions)
            VehicleRow(new ListingCustom("vehicles." + action.Path, KindVehicleControl, action.LabelText) { Tag = action }, order++);
    }

    private void BuildVehicleDevices()
    {
        var gear = BindingMap?.Vehicles.Devices;
        if (gear == null || gear.Version == _vehicleDeviceVersion)
            return;
        _vehicleDeviceVersion = gear.Version;
        foreach (var row in _vehicleDeviceRows)
            _entries.Remove(VehiclePath, row.Key);
        _vehicleDeviceRows.Clear();

        long order = 20;
        foreach (var device in gear.All)
        {
            _vehicleDeviceRows.Add(VehicleRow(new ListingCustom(VehicleDeviceKey + device.Key, KindVehicleDevice, device.Name) { Tag = device },
                System.Math.Min(order++, 99)));
        }
        if (_vehicleDeviceRows.Count > 0)
            return;
        _vehicleDeviceRows.Add(VehicleRow(new ListingLabel(VehicleDeviceKey + "none", "Settings.Vehicles.None".AsLocale("Nothing plugged in"))
        {
            Kind = KindProse,
            DetailText = gear.Supported
                ? "Settings.Vehicles.None.Hint".AsLocale("Plug in a flight stick, a throttle, pedals or a steering wheel and it shows up here by itself. To fly or drive with keys, a gamepad or VR controllers, go to their page")
                : "Settings.Vehicles.Unsupported.Hint".AsLocale("Flight sticks and steering wheels can't be read on this device. To fly or drive with keys, a gamepad or VR controllers, go to their page"),
        }, order));
    }

    private void TickVehicles(float delta)
    {
        if (_activeCategory != VehiclePath || BindingMap is not { } map)
            return;
        _vehiclePreview?.Step(delta, GearDevices);
        if (map.Vehicles.Version != _vehicleVersion)
        {
            _vehicleVersion = map.Vehicles.Version;
            BuildVehicleDevices();
            _entryView?.RefreshValues();
        }
        foreach (var row in _vehicleLive)
            row.Tick();
    }

    internal readonly record struct VehicleRowState(string Words, bool Bound, bool Asking, bool Warn, LocaleText First, bool CanInvert, LocaleText Third, bool HasThird);

    private static readonly LocaleText SetLabel = "Settings.Vehicles.Set".AsLocale("Set");
    private static readonly LocaleText CancelLabel = "Modal.Cancel".AsLocale("Cancel");

    internal VehicleRowState DescribeVehicle(InputAction action) => BindingMap is { } map ? DescribeGear(map.Vehicles, action) : default;

    private VehicleRowState DescribeGear(VehicleSetup gear, InputAction action)
    {
        if (ReferenceEquals(gear.Learning, action))
            return new VehicleRowState(AskFor(gear, action).Resolve(), false, true, false, CancelLabel, false, default, false);

        var first = gear.GearOn(action);
        if (ReferenceEquals(gear.GaveUpOn, action))
            return new VehicleRowState("Settings.Vehicles.GaveUp".AsLocale("Nothing moved, press Set to try again").Resolve(), first != null, false, true, SetLabel, false, default, false);
        if (first == null)
            return new VehicleRowState("Settings.Vehicles.NotSet".AsLocale("Not set").Resolve(), false, false, false, SetLabel, false, default, false);

        // the device name goes last, some are long enough to run off the row
        string words = DescribeHardware(action);
        gear.AlsoOn(action, _vehicleAlso);
        if (_vehicleAlso.Count > 0)
            words = "Settings.Vehicles.Also".AsLocale("{0}, also {1}", words, JoinLabels(_vehicleAlso)).Resolve();
        words += ", " + gear.NameOf(PeripheralControl.Of(first.Control).Device);
        bool away = !gear.IsPluggedIn(first);
        if (away)
            words = "Settings.Vehicles.Away".AsLocale("Not plugged in: {0}", words).Resolve();
        else if (first.IsGuess)
            words = "Settings.Vehicles.Guess".AsLocale("Guess: {0}", words).Resolve();

        bool axis = PeripheralControl.Of(first.Control).IsAxis;
        bool moves = action.Kind != InputActionKind.Digital;
        return new VehicleRowState(words, true, false, away, SetLabel, moves && (axis || PeripheralControl.Of(first.Control).IsHat),
            "Settings.Vehicles.Deadzone".AsLocale("Dead zone {0}%", (int)MathF.Round(first.Deadzone * 100f)), moves && axis);
    }

    private static string DescribeHardware(InputAction action)
    {
        var parts = new List<string>();
        foreach (var binding in action.Bindings)
        {
            if (binding.Control.Device != InputDeviceKind.Peripheral)
                continue;
            string words = PeripheralControl.Of(binding.Control).Describe();
            if (!parts.Contains(words))
                parts.Add(words);
        }
        return string.Join(", ", parts);
    }

    private static string JoinLabels(List<InputAction> actions)
    {
        var labels = new List<string>(actions.Count);
        foreach (var action in actions)
            labels.Add(action.Label);
        return string.Join(", ", labels);
    }

    private static LocaleText AskFor(VehicleSetup gear, InputAction action) => gear.LearnStep switch
    {
        VehicleLearnStep.LetGo => "Settings.Vehicles.Ask.LetGo".AsLocale("Got it, now let go"),
        VehicleLearnStep.OtherWay => "Settings.Vehicles.Ask.OtherWay".AsLocale("Now the one for the other way"),
        VehicleLearnStep.Up => "Settings.Vehicles.Ask.Up".AsLocale("Now push it up"),
        VehicleLearnStep.Left => "Settings.Vehicles.Ask.Left".AsLocale("Now push it left"),
        VehicleLearnStep.Down => "Settings.Vehicles.Ask.Down".AsLocale("Now push it down"),
        _ => gear.MotionOf(action) switch
        {
            VehicleMotion.Back => "Settings.Vehicles.Ask.Back".AsLocale("Pull the control you want for {0} back, as if to climb", action.Label),
            VehicleMotion.Lever => "Settings.Vehicles.Ask.Lever".AsLocale("Push the lever you want for {0} all the way to full", action.Label),
            VehicleMotion.Pedal => "Settings.Vehicles.Ask.Pedal".AsLocale("Press the pedal you want for {0} all the way", action.Label),
            VehicleMotion.Press => "Settings.Vehicles.Ask.Press".AsLocale("Press the button you want for {0}", action.Label),
            VehicleMotion.Look => "Settings.Vehicles.Ask.Look".AsLocale("Push the hat you want for {0} to the right", action.Label),
            _ => "Settings.Vehicles.Ask.Right".AsLocale("Move the control you want for {0} to the right", action.Label),
        },
    };

    internal float2 VehicleValue(InputAction action) => _vehiclePreview?.ValueOf(action) ?? float2.Zero;

    internal float VehicleDeadzone(InputAction action) => BindingMap?.Vehicles.DeadzoneOf(action) ?? 0f;

    internal string VehicleJobsOf(VehicleDevice device, int axis)
    {
        if (BindingMap is not { } map)
            return string.Empty;
        var at = new PeripheralControl(device.Key, PeripheralPart.Axis, axis);
        _vehicleAlso.Clear();
        foreach (var set in map.Vehicles.Sets)
        {
            foreach (var action in set.Actions)
            {
                foreach (var binding in action.Bindings)
                {
                    if (binding.Control.Device == InputDeviceKind.Peripheral && at.Touches(PeripheralControl.Of(binding.Control)) && !_vehicleAlso.Contains(action))
                        _vehicleAlso.Add(action);
                }
            }
        }
        return _vehicleAlso.Count == 0 ? string.Empty : JoinLabels(_vehicleAlso);
    }

    internal static LocaleText VehicleKindName(VehicleDeviceKind kind) => kind switch
    {
        VehicleDeviceKind.Stick => "Settings.Vehicles.Kind.Stick".AsLocale("Flight stick"),
        VehicleDeviceKind.Throttle => "Settings.Vehicles.Kind.Throttle".AsLocale("Throttle"),
        VehicleDeviceKind.Wheel => "Settings.Vehicles.Kind.Wheel".AsLocale("Steering wheel"),
        VehicleDeviceKind.Pedals => "Settings.Vehicles.Kind.Pedals".AsLocale("Pedals"),
        _ => "Settings.Vehicles.Kind.Other".AsLocale("Other controls"),
    };

    internal void PressVehicleChip(InputAction action, int chip)
    {
        if (BindingMap is not { } map)
            return;
        PressGearChip(map.Vehicles, action, chip);
        _entryView?.RefreshValues();
        MarkDirty();
    }

    private void PressGearChip(VehicleSetup gear, InputAction action, int chip)
    {
        switch (chip)
        {
            case ChipSet when ReferenceEquals(gear.Learning, action):
                gear.CancelLearn();
                break;
            case ChipSet:
                gear.BeginLearn(action);
                break;
            case ChipInvert:
                gear.Invert(action);
                break;
            case ChipThird:
                gear.SetDeadzone(action, NextDeadzone(gear.DeadzoneOf(action)));
                break;
            default:
                gear.CancelLearn();
                gear.Clear(action);
                break;
        }
    }

    private static float NextDeadzone(float now)
    {
        foreach (float step in DeadzoneSteps)
        {
            if (step > now + 0.005f)
                return step;
        }
        return DeadzoneSteps[0];
    }

    internal void SwapVehicleTwins(VehicleDevice device)
    {
        BindingMap?.Vehicles.Swap(device);
        _entryView?.RefreshValues();
    }

    private void AskForgetVehicles()
        => ModalHost.Confirm(Slot,
            "Settings.Vehicles.StartOver.Title".AsLocale("Start over?"),
            "Settings.Vehicles.StartOver.Message".AsLocale("Every control you set by moving a stick, wheel or pedal on this computer is forgotten and guessed again. Keys, gamepad and VR controllers stay as they are"),
            "Settings.Vehicles.StartOver.Button".AsLocale("Start over"), () =>
            {
                if (IsDestroyed)
                    return;
                BindingMap?.Vehicles.ForgetAll();
                _entryView?.RefreshValues();
            });
}
