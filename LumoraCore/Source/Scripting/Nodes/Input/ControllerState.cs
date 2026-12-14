// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Input;
using Lumora.Core.Math;
using Lumora.Script;

namespace Lumora.Core.Scripting;

[Node("Input/Controllers/Controller", Capability.Input,
    Description = "Every control on a VR controller, the right unless right is off: how far the trigger is pulled, 0 to 1, where the thumbstick points, each axis -1 to 1, and the rest. Primary and secondary are a and b, or x and y on a two-button left hand. On a split pad faceLeft and faceUp are x and y on the right hand, and the left hand's d-pad is down, right, left and up on primary, secondary, faceLeft and faceUp. Controller Face Buttons gives them by what is printed on them. User unwired reads this machine's, so in a flow on the host, the host's. Wire User to read that person's from any machine.",
    Keywords = "gamepad, buttons, controller buttons, controller trigger, axis, joystick, stick")]
[FormerName("TriggerPull", Ports = "value=trigger")]
[FormerName("ThumbstickTilt", Ports = "value=stick")]
public sealed class ControllerState : ReadNode
{
    [return: Port("trigger")]
    public static float Run(ScriptContext ctx, out bool triggerPressed, out float grip, out bool gripPressed, out float gripForce,
        out float2 stick, out bool stickPressed, out bool stickTouched, out float2 touchpad, out bool touchpadPressed,
        out bool touchpadTouched, out bool primary, out bool secondary, out bool menu, out bool triggerTouched,
        out bool primaryTouched, out bool secondaryTouched, out bool faceLeft, out bool faceLeftTouched, out bool faceUp,
        out bool faceUpTouched, out bool shoulder, out bool shoulderTouched, bool right = true, [TellsUnwired] User? user = null)
    {
        var seen = ScriptControllers.Read(ctx, user, right);
        triggerPressed = seen.Has(ControllerSample.TriggerPressed);
        grip = seen.Grip;
        gripPressed = seen.Has(ControllerSample.GripPressed);
        gripForce = seen.GripForce;
        stick = seen.Stick;
        stickPressed = seen.Has(ControllerSample.StickPressed);
        stickTouched = seen.Has(ControllerSample.StickTouched);
        touchpad = seen.Touchpad;
        touchpadPressed = seen.Has(ControllerSample.TouchpadPressed);
        touchpadTouched = seen.Has(ControllerSample.TouchpadTouched);
        primary = seen.Has(ControllerSample.Primary);
        secondary = seen.Has(ControllerSample.Secondary);
        menu = seen.Has(ControllerSample.Menu);
        triggerTouched = seen.Has(ControllerSample.TriggerTouched);
        primaryTouched = seen.Has(ControllerSample.PrimaryTouched);
        secondaryTouched = seen.Has(ControllerSample.SecondaryTouched);
        // the left and top face buttons and the shoulder button of a split pad, never set on two-button controllers
        // - xlinka
        faceLeft = seen.HasExtra(ControllerSample.FaceLeft);
        faceLeftTouched = seen.HasExtra(ControllerSample.FaceLeftTouched);
        faceUp = seen.HasExtra(ControllerSample.FaceUp);
        faceUpTouched = seen.HasExtra(ControllerSample.FaceUpTouched);
        shoulder = seen.HasExtra(ControllerSample.Shoulder);
        shoulderTouched = seen.HasExtra(ControllerSample.ShoulderTouched);
        return seen.Trigger;
    }
}
