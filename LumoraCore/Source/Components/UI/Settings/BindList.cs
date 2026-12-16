// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Lumora.Core.Input;
using Lumora.Core.Input.Actions;
using Lumora.Core.Localization;
using Cat = Lumora.Core.Input.Actions.InputControlCatalog;

namespace Lumora.Core.Components.UI;

internal enum BindPage
{
    Keys,
    Pad,
    VR,
}

// which keybinds go on which device's page and what was changed there - xlinka
internal static class BindList
{
    private static readonly InputDeviceKind[] Keys = { InputDeviceKind.Keyboard, InputDeviceKind.Mouse };
    private static readonly InputDeviceKind[] Pad = { InputDeviceKind.Gamepad };
    private static readonly InputDeviceKind[] VR = { InputDeviceKind.VRController };

    public static InputDeviceKind[] DevicesOf(BindPage page) => page switch
    {
        BindPage.Keys => Keys,
        BindPage.Pad => Pad,
        _ => VR,
    };

    // one that does nothing on this device is left off unless something was already bound there
    public static bool Lists(InputBindingMap map, BindPage page, InputAction action)
        => action.Rebindable && (DoesSomething(map, page, action) || !map.IsStock(action, DevicesOf(page)));

    private static bool DoesSomething(InputBindingMap map, BindPage page, InputAction action)
    {
        var loco = map.Locomotion;
        var menu = map.Menu;
        bool hand = action.Set.Side != Chirality.None;
        var mine = action.Set.Side == Chirality.Left ? map.Left : map.Right;
        bool raw = action == loco.LeftStick || action == loco.RightStick;
        // only used in a headset, a screen has one pointer and no desktop tab
        bool headset = hand && (action == mine.Select || action == mine.TouchScroll || action == mine.Strength
            || action == mine.DesktopLeftClick || action == mine.DesktopRightClick || action == mine.DesktopScroll);
        bool steersDash = action == menu.Click || action == menu.Back || action == menu.Point || action == menu.Scroll;
        bool carries = hand && (action == mine.HoldScroll || action == mine.HoldLook);
        return page switch
        {
            BindPage.Keys => !raw && !headset && !steersDash && action.Set.Side != Chirality.Left && !(hand && action == mine.Stick),
            BindPage.Pad => !raw && !headset && !carries && action != loco.ToggleMouseCapture
                && (action.Set.Side != Chirality.Left || action == mine.Stick),
            // the VR page, the actions left out here only work on a screen
            _ => !carries && !steersDash && action != menu.OpenChat && action.Set != map.Tools.Set && action.Set != map.Camera.Set
                && action != loco.Look && action != loco.FreeLook && action != loco.ToggleMouseCapture && action != loco.ScaleUser
                && action != map.Editing.DeleteHeld && action != map.Editing.DuplicateHeld && action != map.Editing.Inspect
                && !(hand && (action == mine.HoldFreeze || action == mine.NextTool || action == mine.PreviousTool)),
        };
    }

    private static int PlaceOf(InputBindingMap map, InputAction action)
    {
        if (map.Vehicles.Owns(action.Set))
            return action.Set == map.Flying.Set ? 3 : action.Set == map.Driving.Set ? 4 : 5;
        if (action == map.Menu.Click || action == map.Menu.Back || action == map.Menu.Point || action == map.Menu.Scroll)
            return 1;
        var camera = map.Camera;
        if (action == camera.FlyMove || action == camera.FlyVertical || action == camera.FlyFast || action == camera.OrbitZoom
            || action == camera.Unfocus || action == camera.Drag || action == camera.Orbit || action == camera.Zoom || action == camera.ZoomAmount)
            return 2;
        return 0;
    }

    // flying and driving are never active together, other vehicle sets can overlap either one
    private static bool Meet(InputBindingMap map, InputAction a, InputAction b)
    {
        int one = PlaceOf(map, a), two = PlaceOf(map, b);
        return one == two || (one >= 3 && two >= 3 && (one == 5 || two == 5));
    }

    // other actions on the same press that can be active at the same time. pairs that share it by default dont count
    public static List<InputAction> AlsoOn(InputBindingMap map, BindPage page, InputAction action)
    {
        var also = new List<InputAction>();
        var devices = DevicesOf(page);
        foreach (var set in map.Sets)
        {
            foreach (var other in set.Actions)
            {
                if (other != action && Meet(map, action, other) && Shares(map, devices, action.Bindings, other.Bindings)
                    && !Shares(map, devices, map.StockOf(action), map.StockOf(other)))
                    also.Add(other);
            }
        }
        return also;
    }

    private static bool Shares(InputBindingMap map, InputDeviceKind[] devices, IReadOnlyList<InputBinding> one, IReadOnlyList<InputBinding> two)
    {
        foreach (var a in one)
        {
            if (Array.IndexOf(devices, a.Control.Device) < 0)
                continue;
            foreach (var b in two)
            {
                if (b.Control.Device == a.Control.Device && map.PhysicalControl(a.Control) == map.PhysicalControl(b.Control)
                    && SameKeysHeld(a, b) && !OtherHalf(a, b))
                    return true;
            }
        }
        return false;
    }

    // a chord doesnt clash with its bare key, the modifiers have to match
    private static bool SameKeysHeld(InputBinding a, InputBinding b)
    {
        if (a.Modifiers.Count != b.Modifiers.Count)
            return false;
        foreach (var modifier in a.Modifiers)
        {
            bool found = false;
            foreach (var other in b.Modifiers)
                found |= other == modifier;
            if (!found)
                return false;
        }
        return true;
    }

    // same stick but one action on X and the other on Y
    private static bool OtherHalf(InputBinding a, InputBinding b)
        => Cat.IsVectorControl(a.Control) && a.Source != BindingAxis.Auto && b.Source != BindingAxis.Auto && a.Source != b.Source;

    private static readonly char[] Between = { ' ', '+', '/', ',', '(', ')', '•', '-' };

    // every word has to match. a single letter means that key, "ctrl d" must not find every name with a d in it
    public static bool Finds(string search, string name, string hint, string keys)
    {
        var words = search.Split(Between, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        // a lone bracket or slash is a separator but also a key
        if (words.Length == 0)
            return search.Trim().Length == 0 || HasKey(keys, search.Trim());
        foreach (string word in words)
        {
            bool found = HasKey(keys, word) || Has(keys, word, 2)
                || (word.Length == 1 && words.Length == 1 && Starts(name, word)) || Has(name, word, 2) || Has(hint, word, 3);
            if (!found)
                return false;
        }
        return true;
    }

    // scripts without spaces can have a whole word in one character
    private static bool Has(string text, string word, int from)
        => word.Length >= (word[0] >= 0x2E80 ? 1 : from) && (word[0] >= 0x2E80 ? text.Contains(word, StringComparison.CurrentCultureIgnoreCase) : Starts(text, word));

    private static bool Starts(string text, string word)
    {
        foreach (string part in text.Split(Between, StringSplitOptions.RemoveEmptyEntries))
        {
            if (part.StartsWith(word, StringComparison.CurrentCultureIgnoreCase))
                return true;
        }
        return false;
    }

    private static bool HasKey(string keys, string word)
    {
        foreach (string part in keys.Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            if (string.Equals(part, word, StringComparison.CurrentCultureIgnoreCase))
                return true;
        }
        return false;
    }

    public static LocaleText NameOf(InputActionSet set) => set.Name switch
    {
        "Locomotion" => "Binds.Section.Locomotion".AsLocale("Locomotion"),
        "Menu" => "Binds.Section.Menu".AsLocale("Menu"),
        "Voice" => "Binds.Section.Voice".AsLocale("Voice"),
        "Editing" => "Binds.Section.Editing".AsLocale("Editing"),
        "Tools" => "Binds.Section.Tools".AsLocale("Tools"),
        "Camera" => "Binds.Section.Camera".AsLocale("Camera"),
        "Interaction.Left" => "Binds.Section.LeftHand".AsLocale("Left Hand"),
        "Interaction.Right" => "Binds.Section.RightHand".AsLocale("Right Hand"),
        "Flying" => "Settings.Vehicles.Section.Flying".AsLocale("Flying"),
        "Driving" => "Settings.Vehicles.Section.Driving".AsLocale("Driving"),
        "VehicleButtons" => "Binds.Section.VehicleButtons".AsLocale("Vehicle Buttons"),
        _ => set.Label,
    };
}
