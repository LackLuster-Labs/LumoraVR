// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Lumora.Core.Math;

namespace Lumora.Core.Input;

// every controller's controls by the names its own interaction profile gives them, and where the shared sample keeps
// each one, so a script can ask for dpad_left on a split pad without it pretending to be some other controller.
// rows follow the bindings in openxr_action_map.tres, a control the map never binds cant be read so it isnt listed.
// a controller with no row still answers to the shared names - xlinka
public static class ControllerLayouts
{
    public enum Source : byte
    {
        Trigger,
        Squeeze,
        SqueezeForce,
        Stick,
        Pad,
        PadTouch,
        Primary,
        Secondary,
        Menu,
        FaceLeft,
        FaceUp,
        Shoulder,
    }

    public readonly record struct Control(string Name, Source Source);

    public readonly record struct Reading(bool Pressed, bool Touched, float Value, float2 Axis);

    private sealed class Layout
    {
        public readonly Control[] Left;
        public readonly Control[] Right;
        public readonly string LeftNames;
        public readonly string RightNames;

        public Layout(Control[] left, Control[] right)
        {
            Left = left;
            Right = right;
            LeftNames = Names(left);
            RightNames = Names(right);
        }

        private static string Names(Control[] controls)
        {
            var names = new string[controls.Length];
            for (int i = 0; i < controls.Length; i++)
                names[i] = controls[i].Name;
            return string.Join(", ", names);
        }
    }

    private static readonly Dictionary<string, Source> Shared = new(StringComparer.OrdinalIgnoreCase)
    {
        ["trigger"] = Source.Trigger,
        ["squeeze"] = Source.Squeeze,
        ["grip"] = Source.Squeeze,
        ["thumbstick"] = Source.Stick,
        ["stick"] = Source.Stick,
        ["trackpad"] = Source.Pad,
        ["touchpad"] = Source.Pad,
        ["primary"] = Source.Primary,
        ["secondary"] = Source.Secondary,
        ["menu"] = Source.Menu,
    };

    private static Control C(string name, Source source) => new(name, source);

    private static readonly Control[] Wand =
        { C("trigger", Source.Trigger), C("squeeze", Source.Squeeze), C("trackpad", Source.Stick), C("menu", Source.Menu) };

    private static readonly Control[] MotionPair =
    {
        C("trigger", Source.Trigger), C("squeeze", Source.Squeeze), C("thumbstick", Source.Stick), C("trackpad", Source.Pad),
        C("menu", Source.Menu),
    };

    private static readonly Control[] IndexHand =
    {
        C("trigger", Source.Trigger), C("squeeze", Source.Squeeze), C("squeeze_force", Source.SqueezeForce),
        C("thumbstick", Source.Stick), C("trackpad", Source.Pad), C("a", Source.Primary), C("b", Source.Secondary),
        C("system", Source.Menu),
    };

    private static Control[] XY(string menu, params Control[] more) => Join(new[]
    {
        C("trigger", Source.Trigger), C("squeeze", Source.Squeeze), C("thumbstick", Source.Stick), C("x", Source.Primary),
        C("y", Source.Secondary),
    }, menu.Length > 0 ? new[] { C(menu, Source.Menu) } : Array.Empty<Control>(), more);

    private static Control[] AB(string menu, params Control[] more) => Join(new[]
    {
        C("trigger", Source.Trigger), C("squeeze", Source.Squeeze), C("thumbstick", Source.Stick), C("a", Source.Primary),
        C("b", Source.Secondary),
    }, menu.Length > 0 ? new[] { C(menu, Source.Menu) } : Array.Empty<Control>(), more);

    private static Control[] Join(params Control[][] parts)
    {
        var all = new List<Control>();
        foreach (var part in parts)
            all.AddRange(part);
        return all.ToArray();
    }

    // keyed by the last two parts of the profile path, vendor and controller
    private static readonly Dictionary<string, Layout> Layouts = new(StringComparer.OrdinalIgnoreCase)
    {
        // the split pad, its left dpad is four buttons and the right hand has four face buttons
        ["valve/frame_controller_valve"] = new(
            new[]
            {
                C("trigger", Source.Trigger), C("squeeze", Source.Squeeze), C("thumbstick", Source.Stick),
                C("shoulder", Source.Shoulder), C("view", Source.Menu), C("dpad_up", Source.FaceUp),
                C("dpad_down", Source.Primary), C("dpad_left", Source.FaceLeft), C("dpad_right", Source.Secondary),
            },
            new[]
            {
                C("trigger", Source.Trigger), C("squeeze", Source.Squeeze), C("thumbstick", Source.Stick),
                C("shoulder", Source.Shoulder), C("menu", Source.Menu), C("a", Source.Primary), C("b", Source.Secondary),
                C("x", Source.FaceLeft), C("y", Source.FaceUp),
            }),
        ["valve/index_controller"] = new(IndexHand, IndexHand),
        ["oculus/touch_controller"] = new(XY("menu"), AB("system")),
        ["bytedance/pico4_controller"] = new(XY("menu"), AB("")),
        ["hp/mixed_reality_controller"] = new(XY("menu"), AB("menu")),
        ["htc/vive_cosmos_controller"] = new(XY("menu"), AB("")),
        ["htc/vive_focus3_controller"] = new(XY("menu", C("thumbrest", Source.PadTouch)), AB("", C("thumbrest", Source.PadTouch))),
        ["htc/vive_controller"] = new(Wand, Wand),
        ["huawei/controller"] = new(
            new[] { C("trigger", Source.Trigger), C("trackpad", Source.Stick), C("home", Source.Menu) },
            new[] { C("trigger", Source.Trigger), C("trackpad", Source.Stick), C("home", Source.Menu) }),
        ["microsoft/motion_controller"] = new(MotionPair, MotionPair),
        ["samsung/odyssey_controller"] = new(MotionPair, MotionPair),
        ["khr/simple_controller"] = new(
            new[] { C("select", Source.Trigger), C("menu", Source.Menu) },
            new[] { C("select", Source.Trigger), C("menu", Source.Menu) }),
        ["ext/hand_interaction_ext"] = new(
            new[] { C("pinch_ext", Source.Trigger), C("grasp_ext", Source.Squeeze) },
            new[] { C("pinch_ext", Source.Trigger), C("grasp_ext", Source.Squeeze) }),
    };

    // "/interaction_profiles/valve/index_controller" to ("valve", "index_controller"), empty parts for nothing held
    public static (string Vendor, string Name) Split(string? profile)
    {
        if (string.IsNullOrEmpty(profile))
            return (string.Empty, string.Empty);
        var trimmed = profile.TrimEnd('/');
        int last = trimmed.LastIndexOf('/');
        var name = last >= 0 ? trimmed[(last + 1)..] : trimmed;
        if (name == "none")
            return (string.Empty, string.Empty);
        int before = last > 0 ? trimmed.LastIndexOf('/', last - 1) : -1;
        var vendor = last > 0 ? trimmed[(before + 1)..last] : string.Empty;
        return (vendor, name);
    }

    private static Layout? LayoutOf(string? profile)
    {
        var (vendor, name) = Split(profile);
        return name.Length > 0 && Layouts.TryGetValue(vendor + "/" + name, out var layout) ? layout : null;
    }

    // the names that hand's controller has, comma separated, empty for one without a row
    public static string Names(string? profile, bool right)
    {
        var layout = LayoutOf(profile);
        return layout == null ? string.Empty : right ? layout.RightNames : layout.LeftNames;
    }

    // "dpad_up", "/input/dpad_up/click" and "DPad_Up" all name the same control
    private static string Clean(string name)
    {
        var text = name.Trim();
        if (text.StartsWith("/input/", StringComparison.OrdinalIgnoreCase))
            text = text[7..];
        int slash = text.IndexOf('/');
        if (slash > 0)
            text = text[..slash];
        return text;
    }

    public static bool TryFind(string? profile, bool right, string? name, out Source source)
    {
        source = default;
        if (string.IsNullOrWhiteSpace(name))
            return false;
        var wanted = Clean(name);
        return TryFindOwn(profile, right, wanted, out source) || Shared.TryGetValue(wanted, out source);
    }

    // only the names that hand's controller has itself, none of the shared ones
    public static bool TryFindOwn(string? profile, bool right, string? name, out Source source)
    {
        source = default;
        if (string.IsNullOrWhiteSpace(name) || LayoutOf(profile) is not { } layout)
            return false;
        var wanted = Clean(name);
        foreach (var control in right ? layout.Right : layout.Left)
        {
            if (string.Equals(control.Name, wanted, StringComparison.OrdinalIgnoreCase))
            {
                source = control.Source;
                return true;
            }
        }
        return false;
    }

    public static Reading Read(in ControllerSample sample, Source source)
    {
        switch (source)
        {
            case Source.Trigger:
                return new Reading(sample.Has(ControllerSample.TriggerPressed), sample.Has(ControllerSample.TriggerTouched), sample.Trigger, default);
            case Source.Squeeze:
                return new Reading(sample.Has(ControllerSample.GripPressed), false, sample.Grip, default);
            case Source.SqueezeForce:
                return new Reading(sample.GripForce >= 0.5f, false, sample.GripForce, default);
            case Source.Stick:
                return new Reading(sample.Has(ControllerSample.StickPressed), sample.Has(ControllerSample.StickTouched),
                    System.MathF.Min(1f, sample.Stick.Length), sample.Stick);
            case Source.Pad:
                return new Reading(sample.Has(ControllerSample.TouchpadPressed), sample.Has(ControllerSample.TouchpadTouched),
                    System.MathF.Min(1f, sample.Touchpad.Length), sample.Touchpad);
            case Source.PadTouch:
                return new Reading(false, sample.Has(ControllerSample.TouchpadTouched), 0f, default);
            case Source.Primary:
                return Button(sample.Has(ControllerSample.Primary), sample.Has(ControllerSample.PrimaryTouched));
            case Source.Secondary:
                return Button(sample.Has(ControllerSample.Secondary), sample.Has(ControllerSample.SecondaryTouched));
            case Source.Menu:
                return Button(sample.Has(ControllerSample.Menu), false);
            case Source.FaceLeft:
                return Button(sample.HasExtra(ControllerSample.FaceLeft), sample.HasExtra(ControllerSample.FaceLeftTouched));
            case Source.FaceUp:
                return Button(sample.HasExtra(ControllerSample.FaceUp), sample.HasExtra(ControllerSample.FaceUpTouched));
            case Source.Shoulder:
                return Button(sample.HasExtra(ControllerSample.Shoulder), sample.HasExtra(ControllerSample.ShoulderTouched));
            default:
                return default;
        }
    }

    private static Reading Button(bool pressed, bool touched) => new(pressed, touched, pressed ? 1f : 0f, default);
}
