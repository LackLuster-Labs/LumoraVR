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
}
