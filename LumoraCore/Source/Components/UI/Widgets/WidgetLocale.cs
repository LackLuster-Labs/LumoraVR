// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Localization;

namespace Lumora.Core.Components.UI;

public static class WidgetLocale
{
    public static readonly LocaleText NoWorld = "Widget.NoWorld".AsLocale("No world");
    public static readonly LocaleText SpawningOff = "Widget.SpawningOff".AsLocale("Spawning off here");

    public static readonly LocaleText AvatarStudio = "Widget.AvatarStudio.Title".AsLocale("Avatar Studio");
    public static readonly LocaleText Camera = "Widget.Camera.Title".AsLocale("Camera");
    public static readonly LocaleText CameraOn = "Widget.Camera.On".AsLocale("Camera on");
    public static readonly LocaleText EditWidgets = "Widget.EditWidgets.Title".AsLocale("Edit Widgets");
    public static readonly LocaleText FreeformDash = "Widget.FreeformDash.Title".AsLocale("Freeform Dash");
    public static readonly LocaleText LeaveWorld = "Widget.LeaveWorld.Title".AsLocale("Leave World");
    public static readonly LocaleText YouAreHome = "Widget.LeaveWorld.Home".AsLocale("You are home");
    public static readonly LocaleText NewWorld = "Widget.NewWorld.Title".AsLocale("New World");
    public static readonly LocaleText Paste = "Widget.Paste.Title".AsLocale("Paste");
    public static readonly LocaleText NoClipboard = "Widget.Paste.NoClipboard".AsLocale("No clipboard");
    public static readonly LocaleText WorldLoading = "Widget.Paste.Loading".AsLocale("World loading");

    public static readonly LocaleText Offline = "Widget.Connection.Offline".AsLocale("Offline");
    public static readonly LocaleText Solo = "Widget.Connection.Solo".AsLocale("Solo");
    public static readonly LocaleText Connected = "Widget.Connection.Connected".AsLocale("Connected");
    public static LocaleText Hosting(int guests) => "Widget.Connection.Hosting".AsLocale("Hosting ({0})", guests);

    public static readonly LocaleText UsersOnline = "Widget.Directory.Title".AsLocale("Users online");
    public static readonly LocaleText NoCount = "Widget.Directory.NoCount".AsLocale("No count");

    public static readonly LocaleText PeopleHere = "Widget.PeopleHere.Title".AsLocale("PEOPLE HERE");
    public static readonly LocaleText Someone = "Widget.PeopleHere.Someone".AsLocale("Someone");
    public static LocaleText You(string name) => "Widget.PeopleHere.You".AsLocale("{0} (you)", name);

    public static readonly LocaleText PoppedOut = "Widget.PoppedOut.Title".AsLocale("POPPED OUT IN YOUR SPACE");
    public static readonly LocaleText NoneYet = "Widget.PoppedOut.None".AsLocale("None yet");
    public static readonly LocaleText BringBack = "Widget.PoppedOut.BringBack".AsLocale("Bring back");
}
