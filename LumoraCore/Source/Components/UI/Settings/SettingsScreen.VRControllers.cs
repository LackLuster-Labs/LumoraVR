// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Helio.UI.Listing;
using Lumora.Core.Input;
using Lumora.Core.Localization;

namespace Lumora.Core.Components.UI;

public sealed partial class SettingsScreen
{
    private const string VRPath = "controls.vr";

    private static readonly LocaleText VRTitle = "Settings.Controls.VR".AsLocale("VR Controllers");

    // values live in EngineSettings (persisted to the machine settings store, machine-local like
    // tracker smoothing). what the apply sites read: the typed values while on, 0,0,0|0,0,0 while off.
    // off never clears the typed values, so turning it back on restores them -lillypk
    public static Lumora.Core.Math.float3 HandOffsetPosition =>
        EngineSettings.HandOffsetOn
            ? new Lumora.Core.Math.float3(EngineSettings.HandOffsetPosX, EngineSettings.HandOffsetPosY, EngineSettings.HandOffsetPosZ)
            : Lumora.Core.Math.float3.Zero;

    public static Lumora.Core.Math.float3 HandOffsetRotationDegrees =>
        EngineSettings.HandOffsetOn
            ? new Lumora.Core.Math.float3(EngineSettings.HandOffsetPitch, EngineSettings.HandOffsetYaw, EngineSettings.HandOffsetRoll)
            : Lumora.Core.Math.float3.Zero;

    // laser offset rides on top of the hand offset at the beam anchor, separate so the beam can be
    // fine-tuned without moving the hand it leaves from -lillypk
    public static Lumora.Core.Math.float3 LaserOffsetPosition =>
        EngineSettings.LaserOffsetOn
            ? new Lumora.Core.Math.float3(EngineSettings.LaserOffsetPosX, EngineSettings.LaserOffsetPosY, EngineSettings.LaserOffsetPosZ)
            : Lumora.Core.Math.float3.Zero;

    public static Lumora.Core.Math.float3 LaserOffsetRotationDegrees =>
        EngineSettings.LaserOffsetOn
            ? new Lumora.Core.Math.float3(EngineSettings.LaserOffsetPitch, EngineSettings.LaserOffsetYaw, EngineSettings.LaserOffsetRoll)
            : Lumora.Core.Math.float3.Zero;

    // captured slider rows, greyed out while their toggle is off. the items already live in _entries,
    // flipping Interactable plus the per-tick RefreshValues rebind is enough, no entry rebuild needed -lillypk
    private ListingSlider[]? _handOffsetRows;
    private ListingSlider[]? _laserOffsetRows;

    private void ApplyOffsetGating()
    {
        if (_handOffsetRows != null)
            foreach (var row in _handOffsetRows)
                row.Interactable = EngineSettings.HandOffsetOn;
        if (_laserOffsetRows != null)
            foreach (var row in _laserOffsetRows)
                row.Interactable = EngineSettings.LaserOffsetOn;
    }

    private void BuildVRPage()
    {
        _entries.Add(VRPath, new ListingLabel("vr.now", "Settings.Controls.InHand".AsLocale("In your hands"), DescribeVR) { Kind = KindProse });

        Header(VRPath, "Hands", "Settings.Controls.Section.Hands".AsLocale("Hands"));
        _entries.Add(VRPath, new ListingChoice("primaryhand", "Settings.Controls.PrimaryHand".AsLocale("Primary hand"))
        {
            Options = new[]
            {
                "Settings.Controls.PrimaryHand.Left".AsLocale("Left").Resolve(),
                "Settings.Controls.PrimaryHand.Right".AsLocale("Right").Resolve(),
            },
            Read = () => EngineSettings.PrimaryHand == Chirality.Left ? 0 : 1,
            Write = index => EngineSettings.PrimaryHand = index == 0 ? Chirality.Left : Chirality.Right,
            DetailText = "Settings.Controls.PrimaryHand.Hint".AsLocale("The hand you lead with, which menus and world scripts can ask about"),
        });
        // read by each hand as its grip closes in VR, the laser grab never reads it
        var grab = ListingChoice.FromEnum<HandGrabMode>("handgrab", "Settings.Controls.HandGrab".AsLocale("Hand grab"),
            () => EngineSettings.HandGrabMode, v => EngineSettings.HandGrabMode = v);
        grab.Options = new[]
        {
            "Settings.Controls.HandGrab.Palm".AsLocale("Palm").Resolve(),
            "Settings.Controls.HandGrab.Pinch".AsLocale("Pinch").Resolve(),
            "Settings.Controls.HandGrab.Auto".AsLocale("Auto").Resolve(),
            "Settings.Controls.HandGrab.Off".AsLocale("Off").Resolve(),
        };
        grab.DetailText = "Settings.Controls.HandGrab.Hint".AsLocale("Palm takes everything in reach, Pinch only the nearest thing, Auto pinches with the hand on its side, Off leaves grabbing to the laser");
        _entries.Add(VRPath, grab);
        Toggle(VRPath, "handposes", "Settings.Controls.HandPoses".AsLocale("Hands close on items"),
            () => EngineSettings.HandPosesOnItems, v => EngineSettings.HandPosesOnItems = v,
            "Settings.Controls.HandPoses.Hint".AsLocale("Your hand closes around items made for it. Off keeps it exactly where it is tracked"));
        AddPhysicsGrab(VRPath);
        AddHaptics(VRPath);
        // a phone has no grip, and nothing on it to bind
        if (Engine.IsHandheld)
            return;
        Slider(VRPath, "grippressure", "Settings.Controls.GripPressure".AsLocale("Grip Pressure"), SettingsCatalog.GripPressure,
            () => EngineSettings.GripPressure, v => EngineSettings.GripPressure = v, v => $"{v * 100f:0}%").DetailText =
            "Settings.Controls.GripPressure.Hint".AsLocale("How hard you squeeze before the grip grabs. Force sensing grips read the squeeze, others how far the grip is pulled");

        Header(VRPath, "handoffset", "Settings.Controls.Section.HandOffset".AsLocale("Hand offset"));
        Toggle(VRPath, "handoffset.on", "Settings.Controls.HandOffset".AsLocale("Use hand offset"),
            () => EngineSettings.HandOffsetOn, v => EngineSettings.HandOffsetOn = v,
            "Settings.Controls.HandOffset.Hint".AsLocale("Off applies 0,0,0 position and 0,0,0 rotation. Your values are kept for when you turn it back on"));
        _handOffsetRows = new[]
        {
            Slider(VRPath, "handoffset.px", "Settings.Controls.HandOffset.PosX".AsLocale("X Location Offset (Sideways)"), SettingsCatalog.HandOffsetPosition,
                () => EngineSettings.HandOffsetPosX, v => EngineSettings.HandOffsetPosX = v, v => $"{v * 1000f:0} mm", applyOnRelease: true),
            Slider(VRPath, "handoffset.py", "Settings.Controls.HandOffset.PosY".AsLocale("Y Location Offset (Up)"), SettingsCatalog.HandOffsetPosition,
                () => EngineSettings.HandOffsetPosY, v => EngineSettings.HandOffsetPosY = v, v => $"{v * 1000f:0} mm", applyOnRelease: true),
            Slider(VRPath, "handoffset.pz", "Settings.Controls.HandOffset.PosZ".AsLocale("Z Location Offset (Forward)"), SettingsCatalog.HandOffsetPosition,
                () => EngineSettings.HandOffsetPosZ, v => EngineSettings.HandOffsetPosZ = v, v => $"{v * 1000f:0} mm", applyOnRelease: true),
            Slider(VRPath, "handoffset.rx", "Settings.Controls.HandOffset.RotX".AsLocale("X Rotation Offset (Pitch)"), SettingsCatalog.HandOffsetRotation,
                () => EngineSettings.HandOffsetPitch, v => EngineSettings.HandOffsetPitch = v, v => $"{v:0}°", applyOnRelease: true),
            Slider(VRPath, "handoffset.ry", "Settings.Controls.HandOffset.RotY".AsLocale("Y Rotation Offset (Yaw)"), SettingsCatalog.HandOffsetRotation,
                () => EngineSettings.HandOffsetYaw, v => EngineSettings.HandOffsetYaw = v, v => $"{v:0}°", applyOnRelease: true),
            Slider(VRPath, "handoffset.rz", "Settings.Controls.HandOffset.RotZ".AsLocale("Z Rotation Offset (Roll)"), SettingsCatalog.HandOffsetRotation,
                () => EngineSettings.HandOffsetRoll, v => EngineSettings.HandOffsetRoll = v, v => $"{v:0}°", applyOnRelease: true),
        };

        Header(VRPath, "laseroffset", "Settings.Controls.Section.LaserOffset".AsLocale("Laser offset"));
        Toggle(VRPath, "laseroffset.on", "Settings.Controls.LaserOffset".AsLocale("Use laser offset"),
            () => EngineSettings.LaserOffsetOn, v => EngineSettings.LaserOffsetOn = v,
            "Settings.Controls.LaserOffset.Hint".AsLocale("Extra shift on top of the hand offset, only where the beam leaves from. Off applies 0,0,0 position and 0,0,0 rotation. Your values are kept for when you turn it back on"));
        _laserOffsetRows = new[]
        {
            Slider(VRPath, "laseroffset.px", "Settings.Controls.LaserOffset.PosX".AsLocale("X Location Offset (Sideways)"), SettingsCatalog.LaserOffsetPosition,
                () => EngineSettings.LaserOffsetPosX, v => EngineSettings.LaserOffsetPosX = v, v => $"{v * 1000f:0} mm", applyOnRelease: true),
            Slider(VRPath, "laseroffset.py", "Settings.Controls.LaserOffset.PosY".AsLocale("Y Location Offset (Up)"), SettingsCatalog.LaserOffsetPosition,
                () => EngineSettings.LaserOffsetPosY, v => EngineSettings.LaserOffsetPosY = v, v => $"{v * 1000f:0} mm", applyOnRelease: true),
            Slider(VRPath, "laseroffset.pz", "Settings.Controls.LaserOffset.PosZ".AsLocale("Z Location Offset (Forward)"), SettingsCatalog.LaserOffsetPosition,
                () => EngineSettings.LaserOffsetPosZ, v => EngineSettings.LaserOffsetPosZ = v, v => $"{v * 1000f:0} mm", applyOnRelease: true),
            Slider(VRPath, "laseroffset.rx", "Settings.Controls.LaserOffset.RotX".AsLocale("X Rotation Offset (Pitch)"), SettingsCatalog.LaserOffsetRotation,
                () => EngineSettings.LaserOffsetPitch, v => EngineSettings.LaserOffsetPitch = v, v => $"{v:0}°", applyOnRelease: true),
            Slider(VRPath, "laseroffset.ry", "Settings.Controls.LaserOffset.RotY".AsLocale("Y Rotation Offset (Yaw)"), SettingsCatalog.LaserOffsetRotation,
                () => EngineSettings.LaserOffsetYaw, v => EngineSettings.LaserOffsetYaw = v, v => $"{v:0}°", applyOnRelease: true),
            Slider(VRPath, "laseroffset.rz", "Settings.Controls.LaserOffset.RotZ".AsLocale("Z Rotation Offset (Roll)"), SettingsCatalog.LaserOffsetRotation,
                () => EngineSettings.LaserOffsetRoll, v => EngineSettings.LaserOffsetRoll = v, v => $"{v:0}°", applyOnRelease: true),
        };
        // initial grey-out from the toggles as they stand, the poll keeps it live after this -lillypk
        ApplyOffsetGating();

        AddSheet(BindPage.VR, VRPath, "Settings.Controls.VR.Reset".AsLocale("Every bind on the VR controllers goes back to how it shipped. The other devices stay as they are"));
    }

    private static string DescribeVR()
    {
        if (Engine.IsHandheld)
            return "Settings.Controls.VR.Phone".AsLocale("A phone has no headset, so there are no controllers to set up here").Resolve();
        if (Engine.Current?.InputInterface?.IsVRActive != true)
            return "Settings.Controls.VR.Hint".AsLocale("No headset on. What you set here waits for the next time you wear one, and Change picks the buttons from a list").Resolve();
        return DescribeControllers();
    }

    private static string DescribeControllers()
    {
        var input = Engine.Current?.InputInterface;
        if (input?.IsVRActive != true)
            return "Settings.Controls.VR.None".AsLocale("No headset on").Resolve();
        var driver = input.ActiveVRDriver;
        bool left = input.LeftController is { IsDeviceActive: true }, right = input.RightController is { IsDeviceActive: true };
        string inLeft = ControllerNames.Of(driver?.LeftInteractionProfile), inRight = ControllerNames.Of(driver?.RightInteractionProfile);
        if (!left && !right)
            return "Settings.Controls.VR.Asleep".AsLocale("No controllers awake").Resolve();
        if (left && right)
            return (inLeft == inRight ? "Settings.Controls.VR.Both".AsLocale("{0}, left and right", inLeft)
                : "Settings.Controls.VR.Each".AsLocale("{0} left, {1} right", inLeft, inRight)).Resolve();
        return (left ? "Settings.Controls.VR.Left".AsLocale("{0}, left only", inLeft)
            : "Settings.Controls.VR.Right".AsLocale("{0}, right only", inRight)).Resolve();
    }
}
