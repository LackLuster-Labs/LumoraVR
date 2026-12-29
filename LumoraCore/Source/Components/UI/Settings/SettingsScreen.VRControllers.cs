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

    private void BuildVRPage()
    {
        _entries.Add(VRPath, new ListingLabel("vr.now", "Settings.Controls.InHand".AsLocale("In your hands"), DescribeVR) { Kind = KindProse });

        Header(VRPath, "Hands", "Settings.Controls.Section.Hands".AsLocale("Hands"));
        AddHandControls(VRPath);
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

    private void AddHandControls(string path)
    {
        _entries.Add(path, new ListingChoice("primaryhand", "Settings.Controls.PrimaryHand".AsLocale("Primary hand"))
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
        _entries.Add(path, grab);
    }
}
