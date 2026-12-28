// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Localization;

namespace Lumora.Core;

public static class AvatarWearLocale
{
    public static readonly LocaleText NoWorld = "Avatar.Wear.NoWorld".AsLocale("You are not in a world yet.");
    public static readonly LocaleText NoBody = "Avatar.Wear.NoBody".AsLocale("This world is still loading.");
    public static readonly LocaleText WorldDecides = "Avatar.Wear.WorldDecides".AsLocale("This world does not let you change your avatar.");
    public static readonly LocaleText SignedOut = "Avatar.Wear.SignedOut".AsLocale("Sign in to wear your avatars.");
    public static readonly LocaleText Unreachable = "Avatar.Wear.Unreachable".AsLocale("Your avatars can't be reached right now.");
    public static readonly LocaleText Broken = "Avatar.Wear.Broken".AsLocale("This avatar's file is damaged and can't be opened.");
    public static LocaleText Gone(string name) => "Avatar.Wear.Gone".AsLocale("\"{0}\" is no longer in your inventory.", name);
    public static LocaleText PuttingOn(string name) => "Avatar.Wear.PuttingOn".AsLocale("Putting on \"{0}\"...", name);
    public static readonly LocaleText TakenOff = "Avatar.Wear.TakenOff".AsLocale("You are back in the plain look.");
    public static readonly LocaleText TakenOffStanding = "Avatar.Wear.TakenOff.Standing".AsLocale("You are back in the plain look. Your avatar is not saved, so it stands beside you.");

    // one line on the spawn card, keep them short
    public static readonly LocaleText WouldNotGoOn = "Avatar.Wear.WouldNotGoOn".AsLocale("It would not go on");
    public static readonly LocaleText WhyBlocked = "Avatar.Wear.Why.Blocked".AsLocale("It carries an Equip Block");
    public static readonly LocaleText WhyTaken = "Avatar.Wear.Why.Taken".AsLocale("Someone else is wearing or holding it");
    public static readonly LocaleText WhyNoCopy = "Avatar.Wear.Why.NoCopy".AsLocale("No copy of it could be made for you");
    public static readonly LocaleText WhySpine = "Avatar.Wear.Why.Spine".AsLocale("Its hips and chest bones aren't joined");
    public static readonly LocaleText WhyFourLegs = "Avatar.Wear.Why.FourLegs".AsLocale("Its four legs could not be set up");
    public static readonly LocaleText WhyBody = "Avatar.Wear.Why.Body".AsLocale("Its body could not be set up");
    public static readonly LocaleText WhyNoRig = "Avatar.Wear.Why.NoRig".AsLocale("It has no bones a body can move");
    public static readonly LocaleText WhyNoParts = "Avatar.Wear.Why.NoParts".AsLocale("Nothing on it fits a body");
    public static LocaleText StandingWhy(string name, LocaleText why) => "Avatar.Wear.StandingWhy".AsLocale("\"{0}\" is in front of you, but it would not go on. {1}.", name, why);
    public static LocaleText RefusedWhy(string name, LocaleText why) => "Avatar.Wear.RefusedWhy".AsLocale("\"{0}\" would not go on. {1}.", name, why);
}
