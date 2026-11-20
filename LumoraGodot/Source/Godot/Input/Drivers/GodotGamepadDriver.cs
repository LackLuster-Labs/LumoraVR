// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Godot;
using Lumora.Core.Input;
using Lumora.Core.Math;
using LumoraLogger = Lumora.Core.Logging.Logger;

namespace Lumora.Source.Godot.Input.Drivers;

// use SDL database mappings, unknown layouts are ignored - xlinka
// first connected pad wins so a second drifting pad cannot add input - xlinka
public class GodotGamepadDriver : IGamepadDriver, IInputDriver
{
	public int UpdateOrder => 0;

	// stick hardware rests a bit off centre and loosens with wear, shite. every pad axis has to clear this floor to
	// count as movement, per-action deadzones sit on top
	private const float StickDeadzone = 0.12f;

	// under this is a finger resting on the trigger, not a pull
	private const float TriggerFloor = 0.05f;

	private int _activeSlot = -1;
	private string _activeName = string.Empty;
	private int _connectedCount;
	private bool _subscribed;
	private readonly List<int> _connected = new();

	public string ActivePadName => _activeName;
	public int ConnectedPadCount => _connectedCount;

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
		// state is pulled in UpdateGamepad, which the input interface calls with the device
	}

	private void OnJoyConnectionChanged(long device, bool connected)
	{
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
				// no database entry = meaningless indices, see the class comment
				if (!global::Godot.Input.IsJoyKnown(slot))
					continue;
				_connected.Add(slot);
			}
		}
		catch (Exception ex)
		{
			LumoraLogger.Warn($"GodotGamepadDriver: could not enumerate joypads: {ex.Message}");
		}

		_connectedCount = _connected.Count;

		if (_activeSlot >= 0 && _connected.Contains(_activeSlot))
			return;

		_activeSlot = _connected.Count > 0 ? _connected[0] : -1;
		_activeName = _activeSlot >= 0 ? global::Godot.Input.GetJoyName(_activeSlot) : string.Empty;
		if (_activeSlot >= 0)
			LumoraLogger.Debug($"GodotGamepadDriver: active pad is slot {_activeSlot} '{_activeName}' ({_connectedCount} connected)");
	}

	public void UpdateGamepad(Gamepad gamepad, float deltaTime)
	{
		if (gamepad == null)
			return;

		// cheap to re-check every frame, catches a pad that turned up with no signal like a runtime that doesnt emit one or
		// a device re-enumerating
		RefreshConnected();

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
		// some pads rest triggers at -1 and pull to +1, not 0..1
		if (value < 0f)
			value = (value + 1f) * 0.5f;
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
