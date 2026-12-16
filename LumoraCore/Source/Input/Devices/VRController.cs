// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Numerics;
using Lumora.Core.Input.Worn;

namespace Lumora.Core.Input;

public enum VRControllerSide
{
    Left,
    Right
}

public class VRController : InputDevice
{
    public VRControllerSide Side { get; }

    public string DeviceName { get; set; } = "Unknown Controller";

    // the interaction profile it is bound under right now, empty with none
    public string Profile { get; set; } = string.Empty;

    private BatteryState _battery = BatteryState.Unknown;

    public BatteryState Battery { get => _battery; set => _battery = value; }

    // 0 to 1, -1 when the runtime doesn't report it
    public float BatteryLevel { get => _battery.Level; set => _battery.Level = value; }

    public Vector3 Position { get; set; }
    public Quaternion Rotation { get; set; }
    public Vector3 Velocity { get; set; }
    public Vector3 AngularVelocity { get; set; }

    public float TriggerValue { get; set; }

    // HasTriggerClick = the bound profile has a real click path
    // without one the click is the runtime cutting the value at a depth we cant see, so deep comes off the value
    public bool TriggerClick { get; set; }
    public bool HasTriggerClick { get; set; }

    // hand tracking feeds the pinch as the trigger, no deep level
    public bool TriggerIsPinch { get; set; }

    // latched once a frame in Advance, see TriggerLatch. Deep only under a held press
    public bool TriggerPressed => _trigger.Held;
    public bool TriggerDeep => _trigger.Deep;
    public bool TriggerDeepPressed => _trigger.DeepPressed;
    public bool TriggerDeepReleased => _trigger.DeepReleased;

    // squeeze sits above zero from just holding a force handle, press comes off force there, off value elsewhere
    // keep the gap between the two thresholds wide, it stops a resting hand chattering -xlinka
    // stock press, grip pressure in settings moves it and the release keeps the same share of it -xlinka
    public const float GripPressThreshold = 0.45f;
    public const float GripReleaseThreshold = 0.28f;

    public static float GripReleaseFor(float press) => press * (GripReleaseThreshold / GripPressThreshold);

    public float GripValue { get; set; }
    public float GripForce { get; set; }
    public bool HasGripForce { get; set; }
    public bool GripPressed { get; private set; }

    public float Trigger => TriggerValue;
    public float Grip => GripValue;

    public Vector2 ThumbstickPosition { get; set; }
    public bool ThumbstickPressed { get; set; }
    public bool ThumbstickTouched { get; set; }

    public Vector2 TouchpadPosition { get; set; }
    public bool TouchpadPressed { get; set; }
    public bool TouchpadTouched { get; set; }

    // finger resting on the control, false on controllers without touch sensing
    public bool TriggerTouched { get; set; }
    public bool PrimaryButtonTouched { get; set; }
    public bool SecondaryButtonTouched { get; set; }

    // A/X, B/Y, and the app menu button where the profile has one
    public bool PrimaryButtonPressed { get; set; }
    public bool SecondaryButtonPressed { get; set; }
    public bool MenuButtonPressed { get; set; }

    // extra controls on split pads like Steam Frame, unbound on two-face-button devices
    public bool FaceLeftPressed { get; set; }
    public bool FaceUpPressed { get; set; }
    public bool ShoulderPressed { get; set; }
    public bool FaceLeftTouched { get; set; }
    public bool FaceUpTouched { get; set; }
    public bool ShoulderTouched { get; set; }

    // bound profile has a primary face button. without one the menu button does dash (hold) and context menu (tap)
    // via the charge below
    public bool HasFaceButtons { get; set; }

    // trackpad beside the stick and no face buttons, so mixed reality controllers, the pads press is free so it takes
    // the tap
    // menu opens the dash on a plain press. the charge only stays where menu is the one spare control, wands -xlinka
    public bool HasSparePad { get; set; }

    public float MenuCharge => _menuCharge.Charge;
    public bool MenuHoldFired { get; private set; }
    public bool MenuTapFired { get; private set; }

    private PressLatch _grip;
    private TriggerLatch _trigger;
    private MenuChargeLatch _menuCharge;
    private bool _menuWasDown;
    private bool _padWasDown;

    private float _hapticAmplitude;
    private float _hapticDuration;
    private float _hapticFrequency;

    public VRController(VRControllerSide side)
    {
        Side = side;
    }

    // once a frame, after the driver writes hardware and before actions read
    // drivers write raw values only, every edge with memory is made here so a driver running twice a frame can't double-step it
    public void Advance(float deltaTime, VRController? otherHand)
    {
        float gripSource = HasGripForce ? GripForce : GripValue;
        float gripPress = EngineSettings.GripPressure;
        GripPressed = _grip.Update(gripSource, gripPress, GripReleaseFor(gripPress));

        _trigger.Update(TriggerValue, TriggerClick, HasTriggerClick, !TriggerIsPinch, deltaTime);

        bool sparePad = !HasFaceButtons && HasSparePad;
        bool sharesMenuAndDash = !HasFaceButtons && !sparePad;
        bool otherCharging = otherHand != null && otherHand.MenuCharge > 0f;
        _menuCharge.Update(sharesMenuAndDash && IsDeviceActive && MenuButtonPressed, deltaTime, otherCharging);
        MenuHoldFired = _menuCharge.HoldFired;
        MenuTapFired = _menuCharge.TapFired;
        if (sparePad && IsDeviceActive)
        {
            MenuHoldFired = MenuButtonPressed && !_menuWasDown;
            MenuTapFired = TouchpadPressed && !_padWasDown;
        }
        _menuWasDown = MenuButtonPressed;
        _padWasDown = TouchpadPressed;
    }

    public void ResetLatches()
    {
        _grip.Reset();
        _trigger.Reset();
        _menuCharge.Reset();
        GripPressed = false;
        MenuHoldFired = false;
        MenuTapFired = false;
        // a button still down across a reset is not a fresh press
        _menuWasDown = MenuButtonPressed;
        _padWasDown = TouchpadPressed;
    }

    // all pulses for this hand, scaled by Settings haptics strength, 0 is off. same-frame pulses, strongest plays so
    // a hover tick cant erase a press. frequency 0 = runtime picks -xlinka
    public void TriggerHaptic(float amplitude, float duration, float frequency = 0f)
    {
        amplitude *= EngineSettings.HapticsStrength;
        if (!(amplitude > 0f) || !(duration > 0f))
            return;
        if (amplitude < _hapticAmplitude || (amplitude == _hapticAmplitude && duration <= _hapticDuration))
            return;
        _hapticAmplitude = amplitude;
        _hapticDuration = duration;
        _hapticFrequency = frequency;
    }

    public (float amplitude, float duration, float frequency) GetPendingHaptic()
    {
        var result = (_hapticAmplitude, _hapticDuration, _hapticFrequency);
        _hapticAmplitude = 0;
        _hapticDuration = 0;
        return result;
    }

    public bool IsTracked { get; set; }
}
