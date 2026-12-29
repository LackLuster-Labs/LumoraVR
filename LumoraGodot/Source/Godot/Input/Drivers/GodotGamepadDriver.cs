// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Godot;
using Lumora.Core.Input;
using Lumora.Core.Math;
using Lumora.Source.Godot.Bootstrap;
using LumoraLogger = Lumora.Core.Logging.Logger;

namespace Lumora.Source.Godot.Input.Drivers;

public class GodotGamepadDriver : IGamepadDriver, IInputDriver
{
    public int UpdateOrder => 0;

    // stick hardware rests a bit off centre and loosens with wear, shite. every pad axis has to clear this floor to
    // count as movement, per-action deadzones sit on top
    private const float StickDeadzone = 0.12f;

    // under this is a finger resting on the trigger, not a pull
    private const float TriggerFloor = 0.05f;
    private const float StickActivityPress = 0.35f;
    private const float StickActivityRelease = 0.18f;
    private const float TriggerActivityPress = 0.25f;
    private const float TriggerActivityRelease = 0.10f;
    private const uint LeftStickActivity = 1u << 16;
    private const uint RightStickActivity = 1u << 17;
    private const uint LeftTriggerActivity = 1u << 18;
    private const uint RightTriggerActivity = 1u << 19;
    private static readonly JoyButton[] ActivityButtons =
    {
        JoyButton.A, JoyButton.B, JoyButton.X, JoyButton.Y,
        JoyButton.LeftShoulder, JoyButton.RightShoulder,
        JoyButton.LeftStick, JoyButton.RightStick, JoyButton.Start, JoyButton.Back, JoyButton.Guide,
        JoyButton.DpadUp, JoyButton.DpadDown, JoyButton.DpadLeft, JoyButton.DpadRight
    };

    private int _activeSlot = -1;
    private string _activeName = string.Empty;
    private int _connectedCount;
    private bool _subscribed;
    private bool _selectionReady;
    private readonly List<int> _connected = new();
    private readonly Dictionary<int, uint> _activity = new();
    private readonly List<int> _gone = new();
    private readonly Dictionary<int, bool> _gear = new();

    public string ActivePadName => _activeName;
    public int ConnectedPadCount => _connectedCount;
    public ulong ActivityVersion { get; private set; }

    public void RegisterInputs(InputInterface inputInterface)
    {
        // hot-plug via signal so a pad connected mid-session is picked up the frame it appears
        if (_subscribed)
            return;
        try
        {
            global::Godot.Input.Singleton.JoyConnectionChanged += OnJoyConnectionChanged;
            _subscribed = true;
        }
        catch (Exception ex)
        {
            // losing the signal only costs the log line, RefreshConnected still runs every frame
            LumoraLogger.Warn($"GodotGamepadDriver: hot-plug signal unavailable ({ex.Message}); falling back to polling.");
        }
        RefreshConnected();
    }

    public void UpdateInputs(float deltaTime)
    {
        RefreshSelection();
        _selectionReady = true;
    }

    private void OnJoyConnectionChanged(long device, bool connected)
    {
        int slot = (int)device;
        _activity.Remove(slot);
        _gear.Remove(slot);
        _selectionReady = false;
        if (_activeSlot == slot)
        {
            _activeSlot = -1;
            _activeName = string.Empty;
        }
        RefreshConnected();
        if (connected)
        {
            string name = global::Godot.Input.GetJoyName((int)device);
            LumoraLogger.Debug($"GodotGamepadDriver: pad connected in slot {device} ({name})");
        }
        else
            LumoraLogger.Debug($"GodotGamepadDriver: pad disconnected from slot {device}");
    }

    private void RefreshConnected()
    {
        _connected.Clear();
        try
        {
            foreach (int slot in global::Godot.Input.GetConnectedJoypads())
            {
                // androids fallback layout works even though Godot calls it unknown ffs - xlinka
                if (!AndroidDeviceMode.IsPhone && !global::Godot.Input.IsJoyKnown(slot))
                    continue;
                // a wheel or a flight stick is no pad, its trigger would be the button that gets out of the seat
                if (IsGear(slot))
                    continue;
                AndroidGamepadMapping.EnsureMapping(slot);
                _connected.Add(slot);
            }
        }
        catch (Exception ex)
        {
            LumoraLogger.Warn($"GodotGamepadDriver: could not enumerate joypads: {ex.Message}");
        }

        _connectedCount = _connected.Count;
        _gone.Clear();
        foreach (int slot in _activity.Keys)
            if (!_connected.Contains(slot))
                _gone.Add(slot);
        foreach (int slot in _gone)
            _activity.Remove(slot);

        if (_activeSlot >= 0 && _connected.Contains(_activeSlot))
            return;

        SelectPad(_connected.Count > 0 ? _connected[0] : -1);
    }

    private bool IsGear(int slot)
    {
        if (_gear.TryGetValue(slot, out bool known))
            return known;
        if (GodotPeripheralDriver.IsVehicleGear(slot) is not { } gear)
            return false;
        _gear[slot] = gear;
        return gear;
    }

    private void SelectPad(int slot)
    {
        if (_activeSlot == slot)
            return;
        _activeSlot = slot;
        _activeName = _activeSlot >= 0 ? global::Godot.Input.GetJoyName(_activeSlot) : string.Empty;
        if (_activeSlot >= 0)
            LumoraLogger.Debug($"GodotGamepadDriver: active pad is slot {_activeSlot} '{_activeName}' ({_connectedCount} connected)");
    }

    private void RefreshSelection()
    {
        RefreshConnected();
        if (!AndroidDeviceMode.IsPhone)
            return;

        int selected = -1;
        foreach (int slot in _connected)
        {
            _activity.TryGetValue(slot, out uint previous);
            uint current = 0;
            for (int i = 0; i < ActivityButtons.Length; i++)
                if (global::Godot.Input.IsJoyButtonPressed(slot, ActivityButtons[i]))
                    current |= 1u << i;

            current |= ReadStickActivity(slot, JoyAxis.LeftX, JoyAxis.LeftY, previous, LeftStickActivity);
            current |= ReadStickActivity(slot, JoyAxis.RightX, JoyAxis.RightY, previous, RightStickActivity);
            current |= ReadTriggerActivity(slot, JoyAxis.TriggerLeft, previous, LeftTriggerActivity);
            current |= ReadTriggerActivity(slot, JoyAxis.TriggerRight, previous, RightTriggerActivity);
            _activity[slot] = current;
            if ((current & ~previous) != 0)
                selected = slot;
        }

        if (selected < 0)
            return;
        SelectPad(selected);
        ActivityVersion = unchecked(ActivityVersion + 1);
    }

    private static uint ReadStickActivity(int slot, JoyAxis xAxis, JoyAxis yAxis, uint previous, uint bit)
    {
        float x = global::Godot.Input.GetJoyAxis(slot, xAxis);
        float y = global::Godot.Input.GetJoyAxis(slot, yAxis);
        float threshold = (previous & bit) != 0 ? StickActivityRelease : StickActivityPress;
        return x * x + y * y >= threshold * threshold ? bit : 0;
    }

    private static uint ReadTriggerActivity(int slot, JoyAxis axis, uint previous, uint bit)
    {
        float threshold = (previous & bit) != 0 ? TriggerActivityRelease : TriggerActivityPress;
        return ReadTrigger(slot, axis) >= threshold ? bit : 0;
    }

    public void UpdateGamepad(Gamepad gamepad, float deltaTime)
    {
        if (gamepad == null)
            return;

        // touch controls need the activity edge before they write this frames actions - xlinka
        if (!_selectionReady)
            RefreshSelection();
        _selectionReady = false;

        if (_activeSlot < 0)
        {
            if (gamepad.IsConnected)
            {
                // unplugging with a button down would leave it held forever
                gamepad.ClearState(deltaTime);
                gamepad.UpdateTriggerButtons();
                LumoraLogger.Debug("GodotGamepadDriver: no pad connected");
            }
            gamepad.IsConnected = false;
            gamepad.IsDeviceActive = false;
            gamepad.DeviceName = "None";
            gamepad.SlotIndex = -1;
            return;
        }

        gamepad.IsConnected = true;
        gamepad.IsDeviceActive = true;
        gamepad.DeviceName = _activeName;
        gamepad.SlotIndex = _activeSlot;

        int slot = _activeSlot;

        gamepad.FaceDown.UpdateState(global::Godot.Input.IsJoyButtonPressed(slot, JoyButton.A));
        gamepad.FaceRight.UpdateState(global::Godot.Input.IsJoyButtonPressed(slot, JoyButton.B));
        gamepad.FaceLeft.UpdateState(global::Godot.Input.IsJoyButtonPressed(slot, JoyButton.X));
        gamepad.FaceUp.UpdateState(global::Godot.Input.IsJoyButtonPressed(slot, JoyButton.Y));
        gamepad.LeftShoulder.UpdateState(global::Godot.Input.IsJoyButtonPressed(slot, JoyButton.LeftShoulder));
        gamepad.RightShoulder.UpdateState(global::Godot.Input.IsJoyButtonPressed(slot, JoyButton.RightShoulder));
        gamepad.LeftStickPress.UpdateState(global::Godot.Input.IsJoyButtonPressed(slot, JoyButton.LeftStick));
        gamepad.RightStickPress.UpdateState(global::Godot.Input.IsJoyButtonPressed(slot, JoyButton.RightStick));
        gamepad.Start.UpdateState(global::Godot.Input.IsJoyButtonPressed(slot, JoyButton.Start));
        gamepad.Back.UpdateState(global::Godot.Input.IsJoyButtonPressed(slot, JoyButton.Back));
        gamepad.Guide.UpdateState(global::Godot.Input.IsJoyButtonPressed(slot, JoyButton.Guide));
        gamepad.DPadUp.UpdateState(global::Godot.Input.IsJoyButtonPressed(slot, JoyButton.DpadUp));
        gamepad.DPadDown.UpdateState(global::Godot.Input.IsJoyButtonPressed(slot, JoyButton.DpadDown));
        gamepad.DPadLeft.UpdateState(global::Godot.Input.IsJoyButtonPressed(slot, JoyButton.DpadLeft));
        gamepad.DPadRight.UpdateState(global::Godot.Input.IsJoyButtonPressed(slot, JoyButton.DpadRight));

        gamepad.LeftTrigger.UpdateValue(ReadTrigger(slot, JoyAxis.TriggerLeft), deltaTime);
        gamepad.RightTrigger.UpdateValue(ReadTrigger(slot, JoyAxis.TriggerRight), deltaTime);
        gamepad.UpdateTriggerButtons();

        gamepad.LeftStick.UpdateValue(ReadStick(slot, JoyAxis.LeftX, JoyAxis.LeftY), deltaTime);
        gamepad.RightStick.UpdateValue(ReadStick(slot, JoyAxis.RightX, JoyAxis.RightY), deltaTime);

        if (gamepad.TryConsumeRumble(out float weak, out float strong, out float duration))
        {
            try
            {
                if (weak <= 0f && strong <= 0f)
                    global::Godot.Input.StopJoyVibration(slot);
                else
                    global::Godot.Input.StartJoyVibration(slot, weak, strong, duration);
            }
            catch (Exception ex)
            {
                LumoraLogger.Warn($"GodotGamepadDriver: rumble failed: {ex.Message}");
            }
        }
    }

    private static float ReadTrigger(int slot, JoyAxis axis)
    {
        float value = global::Godot.Input.GetJoyAxis(slot, axis);
        value = AndroidGamepadMapping.WithDigitalTrigger(slot, axis, value);
        // Godot already normalises mapped triggers to 0..1 - xlinka
        return value <= TriggerFloor ? 0f : Mathf.Clamp(value, 0f, 1f);
    }

    private static float2 ReadStick(int slot, JoyAxis xAxis, JoyAxis yAxis)
    {
        float x = global::Godot.Input.GetJoyAxis(slot, xAxis);
        // joypad Y is down-positive cos why not, engine axes are up-positive and every stick consumer assumes forward is +Y
        float y = -global::Godot.Input.GetJoyAxis(slot, yAxis);

        float magnitude = Mathf.Sqrt(x * x + y * y);
        if (magnitude <= StickDeadzone)
            return float2.Zero;

        // rescale past the deadzone so full deflection still reaches 1, not 1 minus the deadzone
        float scaled = Mathf.Min((magnitude - StickDeadzone) / (1f - StickDeadzone), 1f);
        float factor = scaled / magnitude;
        return new float2(x * factor, y * factor);
    }
}
