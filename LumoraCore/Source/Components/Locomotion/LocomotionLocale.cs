// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Localization;

namespace Lumora.Core.Components;

public static class LocomotionLocale
{
    public static readonly LocaleText Menu = "Menu.Self.Locomotion".AsLocale("Locomotion");
    public static readonly LocaleText MenuDetail = "Menu.Self.Locomotion.Detail".AsLocale("Walk, fly, blink or noclip");

    public static readonly LocaleText Aiming = "Inspector.Blink.Aiming".AsLocale("Aiming");
    public static readonly LocaleText AimDesktop = "Inspector.Blink.Aiming.Desktop".AsLocale("desktop");
    public static readonly LocaleText AimLeft = "Inspector.Blink.Aiming.Left".AsLocale("left");
    public static readonly LocaleText AimRight = "Inspector.Blink.Aiming.Right".AsLocale("right");
    public static readonly LocaleText AimNo = "Inspector.Blink.Aiming.No".AsLocale("no");
    public static readonly LocaleText Tilt = "Inspector.Blink.Tilt".AsLocale("Tilt");
    public static readonly LocaleText Activation = "Inspector.Blink.Activation".AsLocale("Activation");
    public static readonly LocaleText Armed = "Inspector.Blink.Armed".AsLocale("armed");
    public static readonly LocaleText LastHit = "Inspector.Blink.LastHit".AsLocale("Last hit");
    public static readonly LocaleText Landing = "Inspector.Blink.Landing".AsLocale("Landing");
    public static readonly LocaleText LandingValid = "Inspector.Blink.Landing.Valid".AsLocale("valid");
    public static readonly LocaleText LandingNone = "Inspector.Blink.Landing.None".AsLocale("none");
    public static readonly LocaleText Range = "Inspector.Blink.Range".AsLocale("Range");
    public static readonly LocaleText ArcPoints = "Inspector.Blink.ArcPoints".AsLocale("Arc points");
}
