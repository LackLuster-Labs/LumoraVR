// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Threading.Tasks;
using Godot;
using Lumora.Core;
using Lumora.Core.Input;
using Lumora.Core.Input.Worn;
using Lumora.Source.Godot.Bootstrap;

namespace Lumora.Source.Godot.Input.Drivers;

// no headset means no runtime question and no pad means no look at pads, SlimeVR does its own
// what can block is read on a task one at a time and picked up on a later pass, one that hangs for more than a few
// seconds is left where it is and its level goes - xlinka
internal sealed class BatteryDriver : IInputDriver
{
    private const float RuntimeEvery = 5f;
    private const float HeadsetEvery = 30f;
    private const float PadEvery = 20f;
    private const long HangsAfterMs = 10_000;

    private InputInterface? _input;
    private float _runtimeWait, _headsetWait, _padWait;
    private Task<List<PowerSupplies.Supply>>? _supplies;
    private Task<BatteryState>? _pad;
    private long _suppliesAskedAt, _padAskedAt;
    private int _padSlot = -1;
    private bool _padAsked;
    private bool _android, _frame, _windows, _linux;

    public int UpdateOrder => 130;

    public void RegisterInputs(InputInterface inputInterface)
    {
        _input = inputInterface;
        _android = AndroidDeviceMode.IsHeadset;
        _frame = HeadsetDeviceMode.IsSteamFrame;
        _windows = OperatingSystem.IsWindows() && !WinePlatform.IsWine;
        _linux = OperatingSystem.IsLinux();
    }

    public void UpdateInputs(float deltaTime)
    {
        if (_input == null)
            return;
        if (_input.IsVRActive)
            AskRuntime(deltaTime);
        AskHeadset(deltaTime);
        AskPad(deltaTime);
        if (_supplies is { IsCompleted: true } done)
        {
            _supplies = null;
            Take(done.IsCompletedSuccessfully ? done.Result : new List<PowerSupplies.Supply>());
        }
        else if (_supplies != null && Hangs(_suppliesAskedAt))
        {
            _suppliesAskedAt = long.MaxValue;
            Take(new List<PowerSupplies.Supply>());
        }
    }

    private static bool Hangs(long askedAt) => System.Environment.TickCount64 - askedAt > HangsAfterMs;

    private void AskSupplies()
    {
        if (_supplies != null)
            return;
        _suppliesAskedAt = System.Environment.TickCount64;
        _supplies = Task.Run(() => PowerSupplies.Read());
    }

    private void AskRuntime(float deltaTime)
    {
        _runtimeWait -= deltaTime;
        if (_runtimeWait > 0f)
            return;
        _runtimeWait = RuntimeEvery;
        var xr = XRServer.PrimaryInterface;
        if (!OpenXRBattery.Offered(xr))
            return;
        _input!.LeftController.Battery = OpenXRBattery.Read(xr, "/user/hand/left");
        _input.RightController.Battery = OpenXRBattery.Read(xr, "/user/hand/right");
        for (int i = 0; i < _input.InputDeviceCount; i++)
        {
            if (_input.GetDevice(i) is TrackerDevice { IsDeviceActive: true } tracker && TrackerFamilies.Of(tracker.UniqueID) == TrackerFamily.Runtime)
                tracker.Battery = OpenXRBattery.Read(xr, tracker.UniqueID);
        }
    }

    // only when the game runs on the headset itself, streaming from a PC gives no level for it
    private void AskHeadset(float deltaTime)
    {
        if (!_android && !_frame)
            return;
        _headsetWait -= deltaTime;
        if (_headsetWait > 0f)
            return;
        _headsetWait = HeadsetEvery;
        if (_android)
            _input!.HeadDevice.Battery = AndroidBattery.Read();
        else
            AskSupplies();
    }

    private void AskPad(float deltaTime)
    {
        var pad = _input!.Gamepad;
        if (pad is not { IsConnected: true })
        {
            _padSlot = -1;
            return;
        }
        if (pad.SlotIndex != _padSlot)
        {
            _padSlot = pad.SlotIndex;
            _padWait = 0f;
            _padAsked = false;
            pad.Battery = BatteryState.Unknown;
        }
        if (_pad is { IsCompleted: true } done)
        {
            _pad = null;
            if (_padAsked)
                pad.Battery = done.IsCompletedSuccessfully ? done.Result : BatteryState.Unknown;
        }
        else if (_pad != null && Hangs(_padAskedAt))
        {
            pad.Battery = BatteryState.Unknown;
        }
        _padWait -= deltaTime;
        if (_padWait > 0f || _pad != null)
            return;
        _padWait = PadEvery;
        if (_windows)
        {
            int slot = Number("xinput_index", -1);
            if (slot < 0)
                return;
            _padAsked = true;
            _padAskedAt = System.Environment.TickCount64;
            _pad = Task.Run(() => XInputBattery.Read(slot));
        }
        else if (_linux)
        {
            AskSupplies();
        }
    }

    private void Take(List<PowerSupplies.Supply> supplies)
    {
        if (_frame)
        {
            var own = BatteryState.Unknown;
            int count = 0;
            foreach (var supply in supplies)
            {
                if (!supply.OwnMachine)
                    continue;
                own = supply.Battery;
                count++;
            }
            _input!.HeadDevice.Battery = count == 1 ? own : BatteryState.Unknown;
        }
        if (_input!.Gamepad is { IsConnected: true } pad)
            pad.Battery = PowerSupplies.Of(supplies, Number("vendor_id", 0), Number("product_id", 0));
    }

    private int Number(string key, int missing)
        => _padSlot >= 0 && global::Godot.Input.GetJoyInfo(_padSlot).TryGetValue(key, out var value)
           && int.TryParse(value.AsString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int number) ? number : missing;
}
