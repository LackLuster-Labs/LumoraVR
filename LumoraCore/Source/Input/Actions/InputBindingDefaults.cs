// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Core.Input.Actions;

using Cat = InputControlCatalog;

public static class InputBindingDefaults
{
    // G is the chat key, backstep is B. the binding store moves saved overrides off G to this
    public const Key BlinkBackstepKey = Key.B;
    public const Key OldBlinkBackstepKey = Key.G;

    private static readonly ControlRef LeftCtrl = ControlRef.Key(Key.LeftControl);
    private static readonly ControlRef RightCtrl = ControlRef.Key(Key.RightControl);
    private static readonly ControlRef LeftAlt = ControlRef.Key(Key.LeftAlt);
    private static readonly ControlRef RightAlt = ControlRef.Key(Key.RightAlt);
    private static readonly ControlRef LeftShift = ControlRef.Key(Key.LeftShift);
    private static readonly ControlRef RightShift = ControlRef.Key(Key.RightShift);

    // free camera down. ctrl is the camera chord key, the binding store moves saved overrides off ctrl onto this
    public const Key FlyDownKey = Key.C;

    public static void Apply(InputBindingMap map)
    {
        foreach (var action in map.AllActions())
        {
            action.ClearBindings();
            ApplyTo(map, action);
        }
    }

    // assumes the action's bindings are already cleared
    public static void ApplyTo(InputBindingMap map, InputAction action)
    {
        switch (action.Set?.Name)
        {
            case "Locomotion":
                ApplyLocomotion(map, action);
                break;
            case "Interaction.Left":
                ApplyInteraction(map, action, Chirality.Left);
                break;
            case "Interaction.Right":
                ApplyInteraction(map, action, Chirality.Right);
                break;
            case "Menu":
                ApplyMenu(map, action);
                break;
            case "Camera":
                ApplyCamera(map, action);
                break;
            case "Editing":
                ApplyEditing(map, action);
                break;
            case "Voice":
                ApplyVoice(map, action);
                break;
            case "Tools":
                ApplyTools(map, action);
                break;
            case "Flying":
                ApplyFlying(map.Flying, action);
                break;
            case "Driving":
                ApplyDriving(map.Driving, action);
                break;
            case "VehicleButtons":
                ApplyVehicleButtons(map.VehicleButtons, action);
                break;
        }

        foreach (var binding in action.Bindings)
            binding.IsDefault = true;
    }

    private static void ApplyLocomotion(InputBindingMap map, InputAction action)
    {
        var loco = map.Locomotion;

        if (action == loco.Move)
        {
            BindWasd(action);
            action.Bind(ControlRef.VR(Chirality.Left, Cat.VRStick));
            action.Bind(ControlRef.Pad(Cat.PadLeftStick));
        }
        else if (action == loco.Turn)
        {
            // headset turn only. on a screen the pad's right stick is Look, a snap turn there jerks the camera a step
            // on every hard push
            action.Bind(ControlRef.VR(Chirality.Right, Cat.VRStick), BindingAxis.X);
        }
        else if (action == loco.Look)
        {
            action.Bind(ControlRef.Pad(Cat.PadRightStick));
        }
        else if (action == loco.Fly)
        {
            action.Bind(ControlRef.Key(Key.Space), scale: 1f);
            action.Bind(ControlRef.Key(Key.C), scale: -1f);
            // turn owns right stick X, Y is free for altitude
            action.Bind(ControlRef.VR(Chirality.Right, Cat.VRStick), BindingAxis.Y);
            // pads Space and C, same as the keys, jump climbs, crouch sinks
            action.Bind(ControlRef.Pad(Cat.PadFaceDown), scale: 1f);
            action.Bind(ControlRef.Pad(Cat.PadFaceRight), scale: -1f);
            // under a fifth of stick travel is noise. range NOT rescaled so a light push is still a slow climb
            loco.Fly.Deadzone = 0.2f;
            loco.Fly.RescaleDeadzone = false;
        }
        else if (action == loco.Jump)
        {
            action.Bind(ControlRef.Key(Key.Space));
            // stick click not face buttons, A/X jumping on both hands leaves nothing for the context menu and equip
            // actions -xlinka
            action.Bind(ControlRef.VR(Chirality.Left, Cat.VRStickPress));
            action.Bind(ControlRef.VR(Chirality.Right, Cat.VRStickPress));
            action.Bind(ControlRef.Pad(Cat.PadFaceDown));
        }
        else if (action == loco.Sprint)
        {
            action.Bind(ControlRef.Key(Key.LeftShift));
            action.Bind(ControlRef.Key(Key.RightShift));
        }
        else if (action == loco.SprintToggle)
        {
            // a thumb on the stick can't also hold the click, so pad sprint latches on click until the stick returns
            // to rest. Shift stays a hold
            action.Bind(ControlRef.Pad(Cat.PadLeftStickPress));
        }
        else if (action == loco.Crouch)
        {
            // C not ctrl, ctrl is the desktop resize modifier
            action.Bind(ControlRef.Key(Key.C));
            action.Bind(ControlRef.Pad(Cat.PadFaceRight));
        }
        else if (action == loco.SlowWalk)
        {
            // plain Z only, ctrl+Z is undo
            action.Bind(ControlRef.Key(Key.Z));
        }
        else if (action == loco.ToggleMouseCapture)
        {
            action.Bind(ControlRef.Key(Key.Escape));
        }
        // alt is only a modifier in the camera chords and a chord owns its own key, so alt + F and alt + right still
        // reach the camera -xlinka
        else if (action == loco.FreeLook)
        {
            action.Bind(LeftAlt);
        }
        else if (action == loco.Respawn)
        {
            // chord so it owns R while ctrl is down and never also fires the tool secondary
            BindChord(action, ControlRef.Key(Key.R), LeftCtrl, RightCtrl);
        }
        else if (action == loco.ScaleUser)
        {
            action.Bind(new InputBinding(ControlRef.Mouse(Cat.MouseWheel), modifiers: new[] { LeftCtrl }));
            action.Bind(new InputBinding(ControlRef.Mouse(Cat.MouseWheel), modifiers: new[] { RightCtrl }));
        }
        else if (action == loco.LeftStick)
        {
            // per-hand raw sticks stay VR-only. a pad's left stick already walks, reading it as a hand tilt too makes
            // strafing turn
            action.Bind(ControlRef.VR(Chirality.Left, Cat.VRStick));
        }
        else if (action == loco.RightStick)
        {
            action.Bind(ControlRef.VR(Chirality.Right, Cat.VRStick));
        }
        else if (action == loco.BlinkAim)
        {
            action.Bind(ControlRef.Key(Key.T));
            // LB is also the carry resize modifier. a carrying hand holds it, so a resize never aims an arc and drops
            // into a hop
            action.Bind(ControlRef.Pad(Cat.PadLeftShoulder));
        }
        else if (action == loco.BlinkBackstep)
        {
            // B not G, G opens chat
            action.Bind(ControlRef.Key(BlinkBackstepKey));
            action.Bind(ControlRef.Pad(Cat.PadRightStickPress));
        }
    }

    private static void ApplyInteraction(InputBindingMap map, InputAction action, Chirality side)
    {
        var hand = map.Interaction(side);
        // one mouse, one keyboard, desktop hand is the right one, left is VR-only
        bool desktopHand = side == Chirality.Right;

        if (action == hand.Primary)
        {
            action.Bind(ControlRef.VR(side, Cat.VRTrigger));
            if (desktopHand)
            {
                action.Bind(ControlRef.Mouse(Cat.MouseLeft));
                action.Bind(ControlRef.Pad(Cat.PadRightTrigger));
            }
        }
        else if (action == hand.Grab)
        {
            action.Bind(ControlRef.VR(side, Cat.VRGrip));
            if (desktopHand)
            {
                action.Bind(ControlRef.Mouse(Cat.MouseRight));
                action.Bind(ControlRef.Pad(Cat.PadLeftTrigger));
            }
        }
        else if (action == hand.Secondary)
        {
            action.Bind(ControlRef.VR(side, Cat.VRSelectPress));
            if (desktopHand)
            {
                action.Bind(ControlRef.Key(Key.R));
                action.Bind(ControlRef.Pad(Cat.PadRightShoulder));
            }
        }
        else if (action == hand.Select)
        {
            action.Bind(ControlRef.VR(side, Cat.VRSelectPress));
        }
        else if (action == hand.ContextMenu)
        {
            action.Bind(ControlRef.VR(side, Cat.VRSecondary));
            action.Bind(ControlRef.VR(side, Cat.VRMenuTap));
            if (desktopHand)
            {
                action.Bind(ControlRef.Mouse(Cat.MouseMiddle));
                action.Bind(ControlRef.Key(Key.T));
                action.Bind(ControlRef.Pad(Cat.PadFaceUp));
            }
        }
        else if (action == hand.HoldFreeze)
        {
            if (desktopHand)
            {
                action.Bind(ControlRef.Key(Key.E));
                action.Bind(ControlRef.Pad(Cat.PadFaceLeft));
            }
        }
        else if (action == hand.HoldModifier)
        {
            action.Bind(ControlRef.VR(side, Cat.VRStickPress));
            if (desktopHand)
            {
                action.Bind(ControlRef.Key(Key.LeftShift));
                action.Bind(ControlRef.Key(Key.RightShift));
                action.Bind(ControlRef.Pad(Cat.PadLeftShoulder));
            }
        }
        else if (action == hand.HoldScroll)
        {
            if (desktopHand)
                action.Bind(ControlRef.Mouse(Cat.MouseWheel));
        }
        else if (action == hand.HoldLook)
        {
            if (desktopHand)
                action.Bind(ControlRef.Mouse(Cat.MouseDelta));
        }
        else if (action == hand.HoldAxis)
        {
            // a held d-pad needs a rate, not wheel notches, or it applies the wheel distance every frame.
            // use the headset stick rate for push/pull and modified resize - xlinka
            action.Bind(ControlRef.VR(side, Cat.VRStick));
            if (desktopHand)
            {
                action.Bind(ControlRef.Pad(Cat.PadDPadUp), target: BindingAxis.Y, scale: 1f);
                action.Bind(ControlRef.Pad(Cat.PadDPadDown), target: BindingAxis.Y, scale: -1f);
            }
        }
        else if (action == hand.Pointer)
        {
            action.Bind(ControlRef.VR(side, Cat.VRStick));
            if (desktopHand)
            {
                action.Bind(ControlRef.Mouse(Cat.MouseWheel), target: BindingAxis.Y);
                action.Bind(ControlRef.Pad(Cat.PadDPadUp), target: BindingAxis.Y, scale: 1f);
                action.Bind(ControlRef.Pad(Cat.PadDPadDown), target: BindingAxis.Y, scale: -1f);
            }
        }
        else if (action == hand.DesktopLeftClick)
            action.Bind(ControlRef.VR(side, Cat.VRTrigger));
        else if (action == hand.DesktopRightClick)
            action.Bind(ControlRef.VR(side, Cat.VRSelectPress));
        else if (action == hand.DesktopScroll)
            action.Bind(ControlRef.VR(side, Cat.VRStick));
        else if (action == hand.TouchScroll)
        {
            action.Bind(ControlRef.VR(side, Cat.VRPadTouch));
        }
        else if (action == hand.Stick)
        {
            action.Bind(ControlRef.VR(side, Cat.VRStick));
            action.Bind(ControlRef.Pad(side == Chirality.Left ? Cat.PadLeftStick : Cat.PadRightStick));
        }
        else if (action == hand.NextTool)
        {
            // pad has no number row, the d-pad steps through the same tools in the same order
            if (desktopHand)
                action.Bind(ControlRef.Pad(Cat.PadDPadRight));
        }
        else if (action == hand.PreviousTool)
        {
            if (desktopHand)
                action.Bind(ControlRef.Pad(Cat.PadDPadLeft));
        }
        else if (action == hand.Strength)
        {
            action.Bind(ControlRef.VR(side, Cat.VRTrigger));
        }
    }

    private static void ApplyMenu(InputBindingMap map, InputAction action)
    {
        if (action == map.Menu.ToggleDashboard)
        {
            action.Bind(ControlRef.Key(Key.Escape));
            action.Bind(ControlRef.Pad(Cat.PadStart));
            // not the raw menu button, no face buttons means tap or hold, decided on release or full charge
            // a raw edge would open the dash before that -xlinka
            action.Bind(ControlRef.VR(Chirality.Left, Cat.VRPrimary));
            action.Bind(ControlRef.VR(Chirality.Right, Cat.VRPrimary));
            action.Bind(ControlRef.VR(Chirality.Left, Cat.VRMenuHold));
            action.Bind(ControlRef.VR(Chirality.Right, Cat.VRMenuHold));
        }
        else if (action == map.Menu.OpenChat)
        {
            // screen only, a headset has no chat box. Deck has no G so View opens it
            action.Bind(ControlRef.Key(Key.G));
            action.Bind(ControlRef.Pad(Cat.PadBack));
        }
        // tabs in a browser. shift steps back, so ctrl + tab also fires on ctrl + shift + tab and the keys take the
        // previous one first
        else if (action == map.Menu.NextWorld)
            BindChord(action, ControlRef.Key(Key.Tab), LeftCtrl, RightCtrl);
        else if (action == map.Menu.PreviousWorld)
            BindCtrlShift(action, ControlRef.Key(Key.Tab));
        // three keys so a stray press never leaves anything -xlinka
        else if (action == map.Menu.LeaveWorld)
            BindCtrlShift(action, ControlRef.Key(Key.Q));
        else if (action == map.Menu.Click)
            action.Bind(ControlRef.Pad(Cat.PadFaceDown));
        else if (action == map.Menu.Back)
            action.Bind(ControlRef.Pad(Cat.PadFaceRight));
        else if (action == map.Menu.Point)
            action.Bind(ControlRef.Pad(Cat.PadLeftStick));
        else if (action == map.Menu.Scroll)
            action.Bind(ControlRef.Pad(Cat.PadRightStick));
    }

    private static void ApplyCamera(InputBindingMap map, InputAction action)
    {
        var camera = map.Camera;

        if (action == camera.ThirdPerson)
            action.Bind(ControlRef.Key(Key.F5));
        else if (action == camera.FreeCam)
            action.Bind(ControlRef.Key(Key.F6));
        else if (action == camera.FlyMove)
        {
            BindWasd(action);
            action.Bind(ControlRef.Pad(Cat.PadLeftStick));
        }
        else if (action == camera.FlyVertical)
        {
            // C sinks not ctrl, ctrl is the chord key for the cameras drag and focus
            action.Bind(ControlRef.Key(Key.Space), scale: 1f);
            action.Bind(ControlRef.Key(FlyDownKey), scale: -1f);
            action.Bind(ControlRef.Pad(Cat.PadFaceDown), scale: 1f);
            action.Bind(ControlRef.Pad(Cat.PadFaceRight), scale: -1f);
        }
        else if (action == camera.FlyFast)
        {
            action.Bind(ControlRef.Key(Key.LeftShift));
            action.Bind(ControlRef.Key(Key.RightShift));
            action.Bind(ControlRef.Pad(Cat.PadLeftStickPress));
        }
        else if (action == camera.OrbitZoom)
            action.Bind(ControlRef.Mouse(Cat.MouseWheel));
        // photo keys are chords too, shift + F12 is only the timer, ctrl/shift + P never reaches a plain P binding
        // -xlinka
        else if (action == camera.TakePhoto)
        {
            action.Bind(ControlRef.Key(Key.F12));
            BindChord(action, ControlRef.Key(Key.P), LeftCtrl, RightCtrl);
        }
        else if (action == camera.TimedPhoto)
        {
            BindChord(action, ControlRef.Key(Key.F12), LeftShift, RightShift);
            BindChord(action, ControlRef.Key(Key.P), LeftShift, RightShift);
        }
        // view keys are ctrl/alt chords and a chord owns its control while held, see InputBindingMap.Evaluate
        // so ctrl + click focuses a panel without pressing whats under the pointer, ctrl + right drags the camera
        // without grabbing
        else if (action == camera.Focus)
            BindChord(action, ControlRef.Key(Key.F), LeftCtrl, RightCtrl);
        else if (action == camera.Unfocus)
            BindChord(action, ControlRef.Key(Key.F), LeftAlt, RightAlt);
        else if (action == camera.FocusPanel)
            BindChord(action, ControlRef.Mouse(Cat.MouseLeft), LeftCtrl, RightCtrl);
        else if (action == camera.Drag)
            BindChord(action, ControlRef.Mouse(Cat.MouseRight), LeftCtrl, RightCtrl);
        else if (action == camera.Orbit)
            BindChord(action, ControlRef.Mouse(Cat.MouseRight), LeftAlt, RightAlt);
        else if (action == camera.Zoom)
            BindChord(action, ControlRef.Mouse(Cat.MouseWheel), LeftCtrl, RightCtrl);
        // the X key sits between slow walk and crouch with nothing else on it, the thumb button lets one hand hold and
        // scroll - xlinka
        else if (action == camera.ZoomView)
        {
            action.Bind(ControlRef.Key(Key.X));
            action.Bind(ControlRef.Mouse(Cat.MouseButton4));
        }
        else if (action == camera.ZoomAmount)
            action.Bind(ControlRef.Mouse(Cat.MouseWheel));
    }

    private static void ApplyEditing(InputBindingMap map, InputAction action)
    {
        if (action == map.Editing.Paste || action == map.Editing.Copy)
        {
            var key = ControlRef.Key(action == map.Editing.Paste ? Key.V : Key.C);
            action.Bind(new InputBinding(key, modifiers: new[] { LeftCtrl }));
            action.Bind(new InputBinding(key, modifiers: new[] { RightCtrl }));
        }
        else if (action == map.Editing.Undo || action == map.Editing.Redo)
        {
            var key = ControlRef.Key(action == map.Editing.Undo ? Key.Z : Key.Y);
            action.Bind(new InputBinding(key, modifiers: new[] { LeftCtrl }));
            action.Bind(new InputBinding(key, modifiers: new[] { RightCtrl }));
        }
        else if (action == map.Editing.DeleteHeld)
            action.Bind(ControlRef.Key(Key.Delete));
        // a chord owns D while ctrl is down, so duplicating never strafes right as well (issue 400)
        else if (action == map.Editing.DuplicateHeld)
            BindChord(action, ControlRef.Key(Key.D), LeftCtrl, RightCtrl);
        else if (action == map.Editing.Inspect)
            action.Bind(ControlRef.Key(Key.I));
    }

    // no headset or pad talk control, every button there already has a job. bindable from Controls
    private static void ApplyVoice(InputBindingMap map, InputAction action)
    {
        if (action == map.Voice.Talk)
        {
            // ctrl + V is paste, a chord owns V while ctrl is down so pasting never opens the mic
            action.Bind(ControlRef.Key(Key.V));
            action.Bind(ControlRef.Mouse(Cat.MouseButton5));
        }
        else if (action == map.Voice.ToggleMute)
            action.Bind(ControlRef.Key(Key.M));
    }

    private static void ApplyTools(InputBindingMap map, InputAction action)
    {
        var keys = map.Tools.ByKey;
        for (int i = 0; i < keys.Count; i++)
        {
            if (action == keys[i])
                action.Bind(ControlRef.Key((Key)((int)Key.Alpha0 + i)));
        }
        // minus is held for a tool not built yet, till then it puts the tool away like 1
        if (action == map.Tools.PutAway)
            action.Bind(ControlRef.Key(Key.Minus));
    }

    // flying and driving without a stick or wheel. jump leaves the seat, so nothing here may use space, the pad's
    // lower button or a headset stick's click or the handbrake throws you out - xlinka

    private static void ApplyFlying(FlyingActions flying, InputAction action)
    {
        if (action == flying.Roll)
        {
            BindKeys(action, Key.D, Key.A);
            BindKeys(action, Key.RightArrow, Key.LeftArrow);
            action.Bind(ControlRef.Pad(Cat.PadLeftStick), BindingAxis.X);
            action.Bind(ControlRef.VR(Chirality.Right, Cat.VRStick), BindingAxis.X);
        }
        else if (action == flying.Pitch)
        {
            // pulling back climbs
            BindKeys(action, Key.S, Key.W);
            BindKeys(action, Key.DownArrow, Key.UpArrow);
            action.Bind(ControlRef.Pad(Cat.PadLeftStick), BindingAxis.Y, scale: -1f);
            action.Bind(ControlRef.VR(Chirality.Right, Cat.VRStick), BindingAxis.Y, scale: -1f);
        }
        else if (action == flying.Yaw)
        {
            BindKeys(action, Key.E, Key.Q);
            action.Bind(ControlRef.Pad(Cat.PadRightShoulder), scale: 1f);
            action.Bind(ControlRef.Pad(Cat.PadLeftShoulder), scale: -1f);
            action.Bind(ControlRef.VR(Chirality.Left, Cat.VRStick), BindingAxis.X);
        }
        else if (action == flying.Throttle)
        {
            BindKeys(action, Key.R, Key.F);
            BindKeys(action, Key.PageUp, Key.PageDown);
            action.Bind(ControlRef.Pad(Cat.PadRightTrigger), scale: 1f);
            action.Bind(ControlRef.Pad(Cat.PadLeftTrigger), scale: -1f);
            action.Bind(ControlRef.VR(Chirality.Left, Cat.VRStick), BindingAxis.Y);
        }
        else if (action == flying.Brake)
        {
            action.Bind(ControlRef.Key(Key.B));
            action.Bind(ControlRef.Pad(Cat.PadDPadDown));
            action.Bind(ControlRef.VR(Chirality.Left, Cat.VRGrip));
        }
        else if (action == flying.Look)
            action.Bind(ControlRef.Pad(Cat.PadRightStick));
        else if (action == flying.Fire)
        {
            action.Bind(ControlRef.Mouse(Cat.MouseLeft));
            action.Bind(ControlRef.Pad(Cat.PadFaceLeft));
            action.Bind(ControlRef.VR(Chirality.Right, Cat.VRTrigger));
        }
        else if (action == flying.SecondFire)
        {
            action.Bind(ControlRef.Mouse(Cat.MouseRight));
            action.Bind(ControlRef.Pad(Cat.PadFaceRight));
            action.Bind(ControlRef.VR(Chirality.Left, Cat.VRTrigger));
        }
        else if (action == flying.Gear)
        {
            action.Bind(ControlRef.Key(Key.L));
            action.Bind(ControlRef.Pad(Cat.PadDPadUp));
        }
        else if (action == flying.Flaps)
        {
            action.Bind(ControlRef.Key(Key.K));
            action.Bind(ControlRef.Pad(Cat.PadRightStickPress));
        }
    }

    private static void ApplyDriving(DrivingActions driving, InputAction action)
    {
        if (action == driving.Steering)
        {
            BindKeys(action, Key.D, Key.A);
            BindKeys(action, Key.RightArrow, Key.LeftArrow);
            action.Bind(ControlRef.Pad(Cat.PadLeftStick), BindingAxis.X);
            action.Bind(ControlRef.VR(Chirality.Left, Cat.VRStick), BindingAxis.X);
        }
        else if (action == driving.Accelerator)
        {
            action.Bind(ControlRef.Key(Key.W));
            action.Bind(ControlRef.Key(Key.UpArrow));
            action.Bind(ControlRef.Pad(Cat.PadRightTrigger));
            action.Bind(ControlRef.VR(Chirality.Right, Cat.VRTrigger));
        }
        else if (action == driving.Brake)
        {
            action.Bind(ControlRef.Key(Key.S));
            action.Bind(ControlRef.Key(Key.DownArrow));
            action.Bind(ControlRef.Pad(Cat.PadLeftTrigger));
            action.Bind(ControlRef.VR(Chirality.Left, Cat.VRTrigger));
        }
        else if (action == driving.Clutch)
            action.Bind(ControlRef.Key(Key.LeftShift));
        else if (action == driving.Handbrake)
        {
            action.Bind(ControlRef.Key(Key.B));
            action.Bind(ControlRef.Pad(Cat.PadFaceLeft));
            action.Bind(ControlRef.VR(Chirality.Left, Cat.VRGrip));
        }
        else if (action == driving.GearUp)
        {
            action.Bind(ControlRef.Key(Key.E));
            action.Bind(ControlRef.Pad(Cat.PadRightShoulder));
            action.Bind(ControlRef.VR(Chirality.Right, Cat.VRStick), BindingAxis.Y);
        }
        else if (action == driving.GearDown)
        {
            action.Bind(ControlRef.Key(Key.Q));
            action.Bind(ControlRef.Pad(Cat.PadLeftShoulder));
            action.Bind(ControlRef.VR(Chirality.Right, Cat.VRStick), BindingAxis.Y, scale: -1f);
        }
        else if (action == driving.Horn)
        {
            action.Bind(ControlRef.Key(Key.H));
            action.Bind(ControlRef.Pad(Cat.PadDPadUp));
            action.Bind(ControlRef.VR(Chirality.Right, Cat.VRGrip));
        }
    }

    // alt with the number row, the plain numbers already equip tools
    private static void ApplyVehicleButtons(VehicleButtonActions vehicle, InputAction action)
    {
        Key[] keys =
        {
            Key.Alpha1, Key.Alpha2, Key.Alpha3, Key.Alpha4, Key.Alpha5, Key.Alpha6,
            Key.Alpha7, Key.Alpha8, Key.Alpha9, Key.Alpha0, Key.Minus, Key.Equals,
        };
        for (int i = 0; i < keys.Length; i++)
        {
            if (action == vehicle.Buttons[i])
                BindChord(action, ControlRef.Key(keys[i]), LeftAlt, RightAlt);
        }
    }

    private static void BindKeys(InputAction action, Key more, Key less)
    {
        action.Bind(ControlRef.Key(more), scale: 1f);
        action.Bind(ControlRef.Key(less), scale: -1f);
    }

    private static void BindChord(InputAction action, ControlRef control, ControlRef left, ControlRef right)
    {
        action.Bind(new InputBinding(control, modifiers: new[] { left }));
        action.Bind(new InputBinding(control, modifiers: new[] { right }));
    }

    // ctrl + shift on either side
    private static void BindCtrlShift(InputAction action, ControlRef control)
    {
        foreach (var ctrl in new[] { LeftCtrl, RightCtrl })
        {
            foreach (var shift in new[] { LeftShift, RightShift })
                action.Bind(new InputBinding(control, modifiers: new[] { ctrl, shift }));
        }
    }

    private static void BindWasd(InputAction action)
    {
        action.Bind(ControlRef.Key(Key.W), target: BindingAxis.Y, scale: 1f);
        action.Bind(ControlRef.Key(Key.S), target: BindingAxis.Y, scale: -1f);
        action.Bind(ControlRef.Key(Key.A), target: BindingAxis.X, scale: -1f);
        action.Bind(ControlRef.Key(Key.D), target: BindingAxis.X, scale: 1f);
    }
}
