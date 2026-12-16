// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Lumora.Core.Input;
using Lumora.Core.Input.Actions;
using Lumora.Core.Localization;
using Cat = Lumora.Core.Input.Actions.InputControlCatalog;

namespace Lumora.Core.Components.UI;

// the words on a keybind row, like Ctrl + D, Right Trigger or W / A / S / D - xlinka
internal static class BindWords
{
    public static List<BindChip> ChipsOf(InputBindingMap map, InputAction action, InputDeviceKind[] devices)
    {
        var chips = new List<BindChip>();
        var groups = new List<Group>();
        foreach (var binding in action.Bindings)
        {
            if (Array.IndexOf(devices, binding.Control.Device) < 0)
                continue;
            var same = groups.Find(group => group.Takes(binding));
            if (same != null)
                same.Bindings.Add(binding);
            else
                groups.Add(new Group(map, action, binding));
        }

        var ways = new Queue<Group>[] { new(), new(), new(), new() };
        foreach (var group in groups)
        {
            if (group.Step < 0)
                chips.Add(new BindChip(group.Words(), group.Bindings));
            else
                ways[group.Step].Enqueue(group);
        }

        bool both = action.Kind == InputActionKind.Analog2D;
        // read like the keys sit: w a s d, left before right, up before down
        int[] order = both ? new[] { 0, 2, 1, 3 } : Sideways(map, action) ? new[] { 1, 0 } : new[] { 0, 1 };
        while (ways[0].Count + ways[1].Count + ways[2].Count + ways[3].Count > 0)
        {
            bool upright = ways[0].Count > 0 && ways[1].Count > 0, level = ways[2].Count > 0 && ways[3].Count > 0;
            var words = new List<string>();
            var bindings = new List<InputBinding>();
            foreach (int step in order)
            {
                if (!ways[step].TryDequeue(out var group))
                    continue;
                // a key without its opposite says the direction
                bool paired = step < 2 ? upright : level;
                words.Add(paired ? group.Words() : $"{group.Words()} ({WayOf(map, action, step).Resolve()})");
                bindings.AddRange(group.Bindings);
            }
            chips.Add(new BindChip(string.Join(" / ", words), bindings));
        }
        return chips;
    }

    public static string Of(InputBindingMap map, InputBinding binding, bool either = false)
    {
        var parts = new List<string>();
        foreach (var modifier in binding.Modifiers)
            parts.Add(NameOf(map, modifier, either));
        parts.Add(NameOf(map, binding.Control, either));
        return string.Join(" + ", parts);
    }

    // the same key with either ctrl, shift or alt, shown as one
    private sealed class Group
    {
        public readonly List<InputBinding> Bindings = new();
        // direction index, -1 = every direction at once or an action that only has one
        public readonly int Step;
        private readonly InputBindingMap _map;
        private readonly InputAction _action;

        public Group(InputBindingMap map, InputAction action, InputBinding binding)
        {
            _map = map;
            _action = action;
            Bindings.Add(binding);
            Step = StepOf(action, binding);
        }

        public bool Takes(InputBinding binding)
        {
            var first = Bindings[0];
            if (first.Source != binding.Source || first.Target != binding.Target || first.Scale != binding.Scale
                || first.Modifiers.Count != binding.Modifiers.Count || !Twins(first.Control, binding.Control))
                return false;
            foreach (var modifier in binding.Modifiers)
            {
                bool found = false;
                foreach (var other in first.Modifiers)
                    found |= Twins(other, modifier);
                if (!found)
                    return false;
            }
            return true;
        }

        public string Words()
        {
            string words = Of(_map, Bindings[0], either: Bindings.Count > 1);
            if (_action.Kind != InputActionKind.Analog || !Cat.IsVectorControl(Bindings[0].Control))
                return words;
            // a one axis action only takes half of a stick, so say which half
            return (Bindings[0].Source == BindingAxis.X ? "Binds.Key.Sideways".AsLocale("{0} left / right", words)
                : "Binds.Key.Upright".AsLocale("{0} up / down", words)).Resolve();
        }
    }

    private static bool Twins(in ControlRef a, in ControlRef b)
    {
        if (a == b)
            return true;
        return a.Device == InputDeviceKind.Keyboard && b.Device == InputDeviceKind.Keyboard
            && Cat.TryParseKey(a.Control, out var one) && Cat.TryParseKey(b.Control, out var two)
            && ModifierOf(one) is { } family && family == ModifierOf(two);
    }

    private static string? ModifierOf(Key key) => key switch
    {
        Key.LeftShift or Key.RightShift => "Shift",
        Key.LeftControl or Key.RightControl => "Ctrl",
        Key.LeftAlt or Key.RightAlt => "Alt",
        _ => null,
    };

    private static bool Sideways(InputBindingMap map, InputAction action)
        => ReferenceEquals(action, map.Locomotion.Turn) || ReferenceEquals(action, map.Flying.Roll)
            || ReferenceEquals(action, map.Flying.Yaw) || ReferenceEquals(action, map.Driving.Steering);

    // 0 up 1 down 2 left 3 right, a one axis action only uses 0 for plus and 1 for minus
    // -1 = goes every way by itself
    private static int StepOf(InputAction action, InputBinding binding)
    {
        if (action.Kind == InputActionKind.Digital || action is AnalogAction { OneWay: true }
            || Cat.IsVectorControl(binding.Control) || binding.Control == ControlRef.Mouse(Cat.MouseWheel)
            || (binding.Control.Device == InputDeviceKind.VRController && !action.AsksEachWay))
            return -1;
        if (action.Kind == InputActionKind.Analog)
            return binding.Scale >= 0f ? 0 : 1;
        return binding.Target == BindingAxis.X ? binding.Scale >= 0f ? 3 : 2 : binding.Scale >= 0f ? 0 : 1;
    }

    public static LocaleText WayOf(InputBindingMap map, InputAction action, int step)
    {
        if (action.Kind == InputActionKind.Analog2D)
        {
            bool walks = ReferenceEquals(action, map.Locomotion.Move) || ReferenceEquals(action, map.Camera.FlyMove);
            return step switch
            {
                0 => walks ? "Settings.Vehicles.Way.Forward".AsLocale("forward") : "Settings.Vehicles.Way.Up".AsLocale("up"),
                1 => walks ? "Settings.Vehicles.Way.Back".AsLocale("back") : "Settings.Vehicles.Way.Down".AsLocale("down"),
                2 => "Settings.Vehicles.Way.Left".AsLocale("left"),
                _ => "Settings.Vehicles.Way.Right".AsLocale("right"),
            };
        }
        if (Sideways(map, action))
            return step == 0 ? "Settings.Vehicles.Way.Right".AsLocale("right") : "Settings.Vehicles.Way.Left".AsLocale("left");
        if (ReferenceEquals(action, map.Flying.Pitch))
            return step == 0 ? "Settings.Vehicles.Way.NoseUp".AsLocale("nose up") : "Settings.Vehicles.Way.NoseDown".AsLocale("nose down");
        if (ReferenceEquals(action, map.Locomotion.Fly) || ReferenceEquals(action, map.Camera.FlyVertical))
            return step == 0 ? "Settings.Vehicles.Way.Up".AsLocale("up") : "Settings.Vehicles.Way.Down".AsLocale("down");
        if (ReferenceEquals(action, map.Locomotion.ScaleUser))
            return step == 0 ? "Settings.Vehicles.Way.Bigger".AsLocale("bigger") : "Settings.Vehicles.Way.Smaller".AsLocale("smaller");
        if (ReferenceEquals(action, map.Left.HoldScroll) || ReferenceEquals(action, map.Right.HoldScroll))
            return step == 0 ? "Settings.Vehicles.Way.Further".AsLocale("further") : "Settings.Vehicles.Way.Nearer".AsLocale("nearer");
        if (ReferenceEquals(action.Set, map.Camera.Set))
            return step == 0 ? "Settings.Vehicles.Way.Nearer".AsLocale("nearer") : "Settings.Vehicles.Way.Further".AsLocale("further");
        return step == 0 ? "Settings.Vehicles.Way.More".AsLocale("more") : "Settings.Vehicles.Way.Less".AsLocale("less");
    }

    // this press is the touchpad on some controllers and the stick on others, so a picker gives it its own name
    public static string Listed(InputBindingMap map, in ControlRef control)
        => control.Control != Cat.VRSelectPress ? NameOf(map, control, either: false)
            : (control.Side == Chirality.Left ? "Binds.Stick.LeftSelect".AsLocale("Left Stick Press, or the touchpad on Index")
                : "Binds.Stick.RightSelect".AsLocale("Right Stick Press, or the touchpad on Index")).Resolve();

    // either = left and right ctrl, shift or alt get the same name
    private static string NameOf(InputBindingMap map, in ControlRef control, bool either) => control.Device switch
    {
        InputDeviceKind.Keyboard => KeyName(control, either),
        InputDeviceKind.Mouse => MouseName(control).Resolve(),
        InputDeviceKind.Gamepad => PadName(control),
        InputDeviceKind.VRController => VRName(map.PhysicalControl(control)),
        _ => control.Describe(),
    };

    private static string KeyName(in ControlRef control, bool either)
    {
        if (!Cat.TryParseKey(control.Control, out var key))
            return control.Describe();
        if (ModifierOf(key) is { } family)
        {
            var word = family switch
            {
                "Shift" => "Binds.Key.Shift".AsLocale("Shift"),
                "Ctrl" => "Binds.Key.Ctrl".AsLocale("Ctrl"),
                _ => "Binds.Key.Alt".AsLocale("Alt"),
            };
            if (either)
                return word.Resolve();
            return (key is Key.LeftShift or Key.LeftControl or Key.LeftAlt ? "Binds.Key.LeftOne".AsLocale("Left {0}", word.Resolve())
                : "Binds.Key.RightOne".AsLocale("Right {0}", word.Resolve())).Resolve();
        }
        LocaleText name = key switch
        {
            Key.Space => "Binds.Key.Space".AsLocale("Space"),
            Key.Return => "Binds.Key.Enter".AsLocale("Enter"),
            Key.Backspace => "Binds.Key.Backspace".AsLocale("Backspace"),
            Key.Delete => "Binds.Key.Delete".AsLocale("Delete"),
            Key.Insert => "Binds.Key.Insert".AsLocale("Insert"),
            Key.Home => "Binds.Key.Home".AsLocale("Home"),
            Key.End => "Binds.Key.End".AsLocale("End"),
            Key.PageUp => "Binds.Key.PageUp".AsLocale("Page Up"),
            Key.PageDown => "Binds.Key.PageDown".AsLocale("Page Down"),
            Key.CapsLock => "Binds.Key.CapsLock".AsLocale("Caps Lock"),
            Key.Escape => "Binds.Key.Escape".AsLocale("Esc"),
            Key.UpArrow => "Binds.Key.Up".AsLocale("Up Arrow"),
            Key.DownArrow => "Binds.Key.Down".AsLocale("Down Arrow"),
            Key.LeftArrow => "Binds.Key.Left".AsLocale("Left Arrow"),
            Key.RightArrow => "Binds.Key.Right".AsLocale("Right Arrow"),
            _ => default,
        };
        return name.IsEmpty ? control.Describe() : name.Resolve();
    }

    private static LocaleText MouseName(in ControlRef control) => control.Control switch
    {
        Cat.MouseLeft => "Binds.Mouse.Left".AsLocale("Left Click"),
        Cat.MouseRight => "Binds.Mouse.Right".AsLocale("Right Click"),
        Cat.MouseMiddle => "Binds.Mouse.Middle".AsLocale("Middle Click"),
        Cat.MouseButton4 => "Binds.Mouse.Button".AsLocale("Mouse {0}", 4),
        Cat.MouseButton5 => "Binds.Mouse.Button".AsLocale("Mouse {0}", 5),
        Cat.MouseWheel => "Binds.Mouse.Wheel".AsLocale("Mouse Wheel"),
        Cat.MouseDelta => "Binds.Mouse.Move".AsLocale("Mouse Move"),
        _ => control.Control,
    };

    // the names printed on the connected pad, both sets when none is connected
    private static string PadName(in ControlRef control)
    {
        LocaleText name = control.Control switch
        {
            Cat.PadLeftShoulder => "Binds.Stick.LeftBumper".AsLocale("Left Bumper"),
            Cat.PadRightShoulder => "Binds.Stick.RightBumper".AsLocale("Right Bumper"),
            Cat.PadLeftTrigger => "Binds.Stick.LeftTrigger".AsLocale("Left Trigger"),
            Cat.PadRightTrigger => "Binds.Stick.RightTrigger".AsLocale("Right Trigger"),
            Cat.PadLeftStickPress => "Binds.Stick.LeftStickPress".AsLocale("Left Stick Press"),
            Cat.PadRightStickPress => "Binds.Stick.RightStickPress".AsLocale("Right Stick Press"),
            Cat.PadLeftStick => "Binds.Stick.LeftStick".AsLocale("Left Stick"),
            Cat.PadRightStick => "Binds.Stick.RightStick".AsLocale("Right Stick"),
            Cat.PadDPadUp => "Binds.Stick.DPadUp".AsLocale("D-pad Up"),
            Cat.PadDPadDown => "Binds.Stick.DPadDown".AsLocale("D-pad Down"),
            Cat.PadDPadLeft => "Binds.Stick.DPadLeft".AsLocale("D-pad Left"),
            Cat.PadDPadRight => "Binds.Stick.DPadRight".AsLocale("D-pad Right"),
            _ => default,
        };
        if (!name.IsEmpty)
            return name.Resolve();
        return Engine.Current?.InputInterface?.Gamepad is { IsConnected: true }
            ? InputHints.PadName(control.Control, InputHints.Family) : control.Describe();
    }

    private static string VRName(in ControlRef control)
    {
        bool left = control.Side == Chirality.Left;
        LocaleText name = control.Control switch
        {
            Cat.VRTrigger => left ? "Binds.Stick.LeftTrigger".AsLocale("Left Trigger") : "Binds.Stick.RightTrigger".AsLocale("Right Trigger"),
            Cat.VRGrip => left ? "Binds.Stick.LeftGrip".AsLocale("Left Grip") : "Binds.Stick.RightGrip".AsLocale("Right Grip"),
            Cat.VRShoulder => left ? "Binds.Stick.LeftBumper".AsLocale("Left Bumper") : "Binds.Stick.RightBumper".AsLocale("Right Bumper"),
            Cat.VRStick => left ? "Binds.Stick.LeftStick".AsLocale("Left Stick") : "Binds.Stick.RightStick".AsLocale("Right Stick"),
            Cat.VRStickPress or Cat.VRSelectPress => left ? "Binds.Stick.LeftStickPress".AsLocale("Left Stick Press")
                : "Binds.Stick.RightStickPress".AsLocale("Right Stick Press"),
            Cat.VRStickTouch => left ? "Binds.Stick.LeftStickTouch".AsLocale("Left Stick Touch")
                : "Binds.Stick.RightStickTouch".AsLocale("Right Stick Touch"),
            Cat.VRPad => left ? "Binds.Stick.LeftPad".AsLocale("Left Touchpad") : "Binds.Stick.RightPad".AsLocale("Right Touchpad"),
            Cat.VRPadPress => left ? "Binds.Stick.LeftPadPress".AsLocale("Left Touchpad Press")
                : "Binds.Stick.RightPadPress".AsLocale("Right Touchpad Press"),
            Cat.VRPadTouch => left ? "Binds.Stick.LeftPadTouch".AsLocale("Left Touchpad Touch")
                : "Binds.Stick.RightPadTouch".AsLocale("Right Touchpad Touch"),
            Cat.VRMenu => left ? "Binds.Stick.LeftMenu".AsLocale("Left Menu Button") : "Binds.Stick.RightMenu".AsLocale("Right Menu Button"),
            Cat.VRMenuHold => left ? "Binds.Stick.LeftMenuHold".AsLocale("Left Menu Button, held")
                : "Binds.Stick.RightMenuHold".AsLocale("Right Menu Button, held"),
            Cat.VRMenuTap => left ? "Binds.Stick.LeftMenuTap".AsLocale("Left Menu Button, tapped")
                : "Binds.Stick.RightMenuTap".AsLocale("Right Menu Button, tapped"),
            _ => default,
        };
        if (!name.IsEmpty)
            return name.Resolve();
        // A / X, B / Y as printed on the controllers
        string letters = new ControlRef(control.Device, control.Control).Describe();
        return (left ? "Binds.Stick.LeftOne".AsLocale("Left {0}", letters) : "Binds.Stick.RightOne".AsLocale("Right {0}", letters)).Resolve();
    }
}
