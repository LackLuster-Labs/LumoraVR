// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Localization;

namespace Lumora.Core.Components;

public static class UsersLocale
{
    public static readonly LocaleText Profile = "Menu.Person.Profile".AsLocale("Profile");
    public static readonly LocaleText ResetScale = "Menu.Self.ResetScale".AsLocale("Reset Scale");
    public static readonly LocaleText Scaling = "Menu.Self.Scaling".AsLocale("Scaling");
    public static readonly LocaleText ScalingOn = "Menu.Self.Scaling.On".AsLocale("Scaling Enabled");
    public static readonly LocaleText ScalingOff = "Menu.Self.Scaling.Off".AsLocale("Scaling Disabled");
    public static readonly LocaleText ScalingHint = "Menu.Self.Scaling.Hint".AsLocale("On, grip both");
    public static readonly LocaleText ScaleLock = "Menu.Self.ScaleLock".AsLocale("Lock Scale");
    public static readonly LocaleText ScaleLocked = "Menu.Self.ScaleLock.On".AsLocale("Scale Locked");
    public static readonly LocaleText ScaleUnlocked = "Menu.Self.ScaleLock.Off".AsLocale("Scale Unlocked");
    public static readonly LocaleText Calibrate = "Menu.Self.Calibrate".AsLocale("Calibrate Body");
    public static readonly LocaleText CancelCalibration = "Menu.Self.Calibrate.Cancel".AsLocale("Cancel Calibration");
    public static readonly LocaleText ResetCalibration = "Menu.Self.Calibrate.Reset".AsLocale("Reset Calibration");

    public static readonly LocaleText JoinJoining = "WorldLoad.Join.Joining".AsLocale("Joining session...");
    public static readonly LocaleText JoinConnecting = "WorldLoad.Join.Connecting".AsLocale("Connecting...");
    public static readonly LocaleText JoinConnectingSession = "WorldLoad.Join.ConnectingSession".AsLocale("Connecting to session...");
    public static readonly LocaleText JoinPermission = "WorldLoad.Join.Permission".AsLocale("Requesting permission...");
    public static readonly LocaleText JoinLoadingWorld = "WorldLoad.Join.LoadingWorld".AsLocale("Loading world...");
    public static readonly LocaleText JoinReady = "WorldLoad.Join.Ready".AsLocale("Ready!");
    public static readonly LocaleText JoinFailed = "WorldLoad.Join.Failed".AsLocale("Connection failed");
    public static LocaleText JoinComponents(int percent, string status) => "WorldLoad.Join.Components".AsLocale(
        "Loading world components... {0}%\n{1}", percent, status);
    public static readonly LocaleText JoinFinishing = "WorldLoad.Join.Finishing".AsLocale("Finishing up...");
    public static readonly LocaleText JoinAlmostThere = "WorldLoad.Join.AlmostThere".AsLocale("Almost there...");
}
