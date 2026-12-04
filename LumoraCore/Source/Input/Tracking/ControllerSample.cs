// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Math;

namespace Lumora.Core.Input;

// missing or unfocused controllers use Rest with no held input - xlinka
public struct ControllerSample
{
    public const ushort Present = 1 << 0;
    public const ushort Tracked = 1 << 1;
    public const ushort TriggerPressed = 1 << 2;
    public const ushort TriggerTouched = 1 << 3;
    public const ushort GripPressed = 1 << 4;
    public const ushort StickPressed = 1 << 5;
    public const ushort StickTouched = 1 << 6;
    public const ushort TouchpadPressed = 1 << 7;
    public const ushort TouchpadTouched = 1 << 8;
    public const ushort Primary = 1 << 9;
    public const ushort PrimaryTouched = 1 << 10;
    public const ushort Secondary = 1 << 11;
    public const ushort SecondaryTouched = 1 << 12;
    public const ushort Menu = 1 << 13;
    public const ushort FaceButtons = 1 << 14;
    public const ushort ForceSensor = 1 << 15;

    // the extra face buttons and the shoulder button of a split pad like the frame, in Extra since Flags is full
    // - xlinka
    public const ushort FaceLeft = 1 << 0;
    public const ushort FaceLeftTouched = 1 << 1;
    public const ushort FaceUp = 1 << 2;
    public const ushort FaceUpTouched = 1 << 3;
    public const ushort Shoulder = 1 << 4;
    public const ushort ShoulderTouched = 1 << 5;

    public float Trigger;
    public float Grip;
    public float GripForce;
    public float2 Stick;
    public float2 Touchpad;
    public float Battery;
    public ushort Flags;
    public ushort Extra;

    public static ControllerSample Rest => new() { Battery = -1f };

    public readonly bool Has(ushort flag) => (Flags & flag) != 0;

    public readonly bool HasExtra(ushort flag) => (Extra & flag) != 0;

    public static ControllerSample Of(World world, bool right)
    {
        var input = world.Focus == World.WorldFocus.Focused ? Engine.Current?.InputInterface : null;
        var controller = right ? input?.RightController : input?.LeftController;
        if (input == null || !input.IsVRActive || controller == null || !controller.IsDeviceActive)
            return Rest;

        ushort flags = Present;
        if (controller.IsTracked) flags |= Tracked;
        if (controller.TriggerPressed) flags |= TriggerPressed;
        if (controller.TriggerTouched) flags |= TriggerTouched;
        if (controller.GripPressed) flags |= GripPressed;
        if (controller.ThumbstickPressed) flags |= StickPressed;
        if (controller.ThumbstickTouched) flags |= StickTouched;
        if (controller.TouchpadPressed) flags |= TouchpadPressed;
        if (controller.TouchpadTouched) flags |= TouchpadTouched;
        if (controller.PrimaryButtonPressed) flags |= Primary;
        if (controller.PrimaryButtonTouched) flags |= PrimaryTouched;
        if (controller.SecondaryButtonPressed) flags |= Secondary;
        if (controller.SecondaryButtonTouched) flags |= SecondaryTouched;
        if (controller.MenuButtonPressed) flags |= Menu;
        if (controller.HasFaceButtons) flags |= FaceButtons;
        if (controller.HasGripForce) flags |= ForceSensor;

        ushort extra = 0;
        if (controller.FaceLeftPressed) extra |= FaceLeft;
        if (controller.FaceLeftTouched) extra |= FaceLeftTouched;
        if (controller.FaceUpPressed) extra |= FaceUp;
        if (controller.FaceUpTouched) extra |= FaceUpTouched;
        if (controller.ShoulderPressed) extra |= Shoulder;
        if (controller.ShoulderTouched) extra |= ShoulderTouched;

        float battery = controller.BatteryLevel;
        return new ControllerSample
        {
            Trigger = controller.TriggerValue,
            Grip = controller.GripValue,
            GripForce = controller.HasGripForce ? controller.GripForce : 0f,
            Stick = new float2(controller.ThumbstickPosition.X, controller.ThumbstickPosition.Y),
            Touchpad = new float2(controller.TouchpadPosition.X, controller.TouchpadPosition.Y),
            Battery = battery >= 0f && float.IsFinite(battery) ? System.Math.Min(battery, 1f) : -1f,
            Flags = flags,
            Extra = extra,
        };
    }

    // runtime's name for the controller in that hand, empty with no headset
    public static string ProfileOf(InputInterface? input, bool right)
    {
        var driver = input?.ActiveVRDriver;
        return (right ? driver?.RightInteractionProfile : driver?.LeftInteractionProfile) ?? string.Empty;
    }
}
