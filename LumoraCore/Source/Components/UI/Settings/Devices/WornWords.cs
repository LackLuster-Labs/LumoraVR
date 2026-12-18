// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Globalization;
using Lumora.Core.Components.Avatar;
using Lumora.Core.Input;
using Lumora.Core.Input.Worn;
using Lumora.Core.Localization;

namespace Lumora.Core.Components.UI;

internal static class WornWords
{
    public static string NameOf(WornDevice device) => device.Kind switch
    {
        WornKind.LeftController => "Settings.Devices.LeftOf".AsLocale("{0}, left", device.Name).Resolve(),
        WornKind.RightController => "Settings.Devices.RightOf".AsLocale("{0}, right", device.Name).Resolve(),
        _ => device.Name,
    };

    public static string Mark(WornDevice device) => device.Kind switch
    {
        WornKind.Headset => "Settings.Devices.Mark.Head".AsLocale("H").Resolve(),
        WornKind.LeftController => "Settings.Devices.Mark.Left".AsLocale("L").Resolve(),
        WornKind.RightController => "Settings.Devices.Mark.Right".AsLocale("R").Resolve(),
        _ => device.Number.ToString(CultureInfo.InvariantCulture),
    };

    public static string KindOf(WornDevice device) => device.Kind switch
    {
        WornKind.Headset => "Settings.Devices.Kind.Headset".AsLocale("Headset").Resolve(),
        WornKind.LeftController or WornKind.RightController when device.BareHand => string.Empty,
        WornKind.LeftController or WornKind.RightController => "Settings.Devices.Kind.Controller".AsLocale("Controller").Resolve(),
        WornKind.Gamepad => "Settings.Devices.Kind.Gamepad".AsLocale("Gamepad").Resolve(),
        WornKind.Vehicle => "Settings.Devices.Kind.Gear".AsLocale("Flight or driving gear").Resolve(),
        _ => device.Model == device.Source ? string.Empty : device.Model,
    };

    public static string StateOf(WornDevice device) => device.State switch
    {
        WornState.Steady when device.Kind is WornKind.Gamepad or WornKind.Vehicle => "Settings.Devices.State.Connected".AsLocale("connected").Resolve(),
        WornState.Steady => "Settings.Devices.State.Steady".AsLocale("steady").Resolve(),
        WornState.Silent when device.SilentSeconds >= 60 => "Settings.Devices.State.SilentMinutes".AsLocale("no signal for {0} min", device.SilentSeconds / 60).Resolve(),
        WornState.Silent => "Settings.Devices.State.Silent".AsLocale("no signal for {0} s", System.Math.Max(1, device.SilentSeconds)).Resolve(),
        _ => "Settings.Devices.State.Off".AsLocale("off").Resolve(),
    };

    public static string Join(string a, string b)
        => a.Length == 0 ? b : b.Length == 0 ? a : "Settings.Devices.Join".AsLocale("{0}, {1}", a, b).Resolve();

    public static string Line(WornDevice device)
    {
        string line = Join(Join(KindOf(device), device.Source), StateOf(device));
        return device.Battery.Charging ? Join(line, "Settings.Devices.State.Charging".AsLocale("charging").Resolve()) : line;
    }

    public static string TitleOnYou(WornDevice device)
        => device.Kind == WornKind.Tracker && device.Place != BodyNode.NONE && !device.SwitchedOff ? Place(device.Place) : NameOf(device);

    public static string LineOnYou(WornDevice device)
    {
        if (device.Kind != WornKind.Tracker)
            return Line(device);
        if (device.Place == BodyNode.NONE || device.SwitchedOff)
            return Trouble(device);
        return Join(Join(device.GivenName, device.Source), device.NeedsCalibration
            ? "Settings.Devices.State.NeedsCalibration".AsLocale("needs a calibration").Resolve() : StateOf(device));
    }

    // empty for a tracker that works
    public static string Trouble(WornDevice device)
    {
        if (device.SwitchedOff)
            return "Settings.Devices.Tracker.SwitchedOff".AsLocale("Switched off, nothing follows it").Resolve();
        if (device.NeedsCalibration)
            return "Settings.Devices.Tracker.NeedsCalibration".AsLocale("Calibrate to use it here, it was never measured on this spot").Resolve();
        if (device.Place != BodyNode.NONE)
            return string.Empty;
        var part = TrackerRoles.ToBodyNode(device.Role);
        if (device.Role is TrackerRole.Camera or TrackerRole.Keyboard)
            return "Settings.Devices.Tracker.Prop".AsLocale("Set up as a thing, not worn").Resolve();
        if (part != BodyNode.NONE && !TrackerRoles.IsMappable(part))
            return "Settings.Devices.Tracker.NoUse".AsLocale("Not used, avatars don't follow a {0} tracker", PartOf(device.Role)).Resolve();
        return device.LeftOut
            ? "Settings.Devices.Tracker.LeftOut".AsLocale("Lined up with nothing at the last calibration").Resolve()
            : "Settings.Devices.Tracker.Unplaced".AsLocale("Not used yet, pick where it sits").Resolve();
    }

    private static string PartOf(TrackerRole role) => role switch
    {
        TrackerRole.LeftWrist or TrackerRole.RightWrist => "Settings.Devices.Part.Wrist".AsLocale("wrist").Resolve(),
        TrackerRole.LeftShoulder or TrackerRole.RightShoulder => "Settings.Devices.Part.Shoulder".AsLocale("shoulder").Resolve(),
        _ => "Settings.Devices.Part.Chest".AsLocale("chest").Resolve(),
    };

    public static string Place(BodyNode node) => (node switch
    {
        BodyNode.Hips => AvatarLocale.Hips,
        BodyNode.Chest => AvatarLocale.Chest,
        BodyNode.LeftFoot => AvatarLocale.LeftFoot,
        BodyNode.RightFoot => AvatarLocale.RightFoot,
        BodyNode.LeftLowerLeg => AvatarLocale.LeftKnee,
        BodyNode.RightLowerLeg => AvatarLocale.RightKnee,
        BodyNode.LeftLowerArm => AvatarLocale.LeftElbow,
        BodyNode.RightLowerArm => AvatarLocale.RightElbow,
        _ => Nowhere,
    }).Resolve();

    public static readonly LocaleText Nowhere = "Settings.Devices.Nowhere".AsLocale("Nowhere");

    public static string Battery(in BatteryState battery)
    {
        if (battery.HasLevel)
            return "Settings.Devices.Battery.Percent".AsLocale("{0}%", battery.Percent).Resolve();
        return battery.Step switch
        {
            BatteryStep.Full => "Settings.Devices.Battery.Full".AsLocale("full").Resolve(),
            BatteryStep.Medium => "Settings.Devices.Battery.Medium".AsLocale("medium").Resolve(),
            BatteryStep.Low => "Settings.Devices.Battery.Low".AsLocale("low").Resolve(),
            BatteryStep.Empty => "Settings.Devices.Battery.Empty".AsLocale("almost empty").Resolve(),
            _ => "Settings.Devices.Battery.Unknown".AsLocale("no battery info").Resolve(),
        };
    }

    public static string Calibrated(DateTime? at)
        => at is { } when
            ? "Settings.Devices.Tracker.CalibratedOn".AsLocale("Calibrated on {0}", PlayerCulture.Day(when)).Resolve()
            : "Settings.Devices.Tracker.NeverCalibrated".AsLocale("Never calibrated").Resolve();
}
