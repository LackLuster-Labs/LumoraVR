// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Localization;

namespace Lumora.Core.Components;

// Visuals and refusal messages are local, so translations resolve on the reading peer.
public static class WorldLinkLocale
{
    public static readonly LocaleText NoWorld = "Loom.Worlds.NoWorld".AsLocale("no world");
    public static readonly LocaleText NoSession = "Worlds.Link.NoSession".AsLocale("no session");
    public static readonly LocaleText SpawningOff = "Worlds.Link.SpawningOff".AsLocale("spawning is off in this world");
    public static readonly LocaleText MayNotSpawn = "Worlds.Link.MayNotSpawn".AsLocale("you may not spawn items in this world");
    public static readonly LocaleText PrivateSession = "Worlds.Link.Private".AsLocale("private session, nobody else can join it (change Who Can Join in Session settings)");
    public static readonly LocaleText NoAddressYet = "Worlds.Link.NoAddressYet".AsLocale("no join address yet");
    public static readonly LocaleText NotReady = "Worlds.Link.NotReady".AsLocale("not ready");
    public static readonly LocaleText NoAddress = "Worlds.Link.NoAddress".AsLocale("no join address");
    public static readonly LocaleText AlreadyJoining = "Worlds.Link.AlreadyJoining".AsLocale("already joining a world");
    public static readonly LocaleText JoinFailed = "Worlds.Link.JoinFailed".AsLocale("join failed");
    public static LocaleText SavedOn(string machine) => "Worlds.Link.SavedOn".AsLocale("saved on {0}", machine);
    public static readonly LocaleText SavedElsewhere = "Worlds.Link.SavedOnOther".AsLocale("saved on another machine");
    public static LocaleText On(string machine) => "Worlds.Link.On".AsLocale("on {0}", machine);
    public static readonly LocaleText OnOther = "Worlds.Link.OnOther".AsLocale("on another machine");
    public static readonly LocaleText FileGone = "Worlds.Link.FileGone".AsLocale("file is gone");
    public static readonly LocaleText CouldNotOpen = "Worlds.Link.CouldNotOpen".AsLocale("could not open the file");
    public static readonly LocaleText SavedWorld = "Worlds.Orb.InInventory".AsLocale("saved world");
    public static LocaleText Users(int users) => "Worlds.Link.Users".AsLocale("{0, plural, one {# user} other {# users}}", users);
    public static LocaleText UsersOf(int users, int max) => "Worlds.Link.UsersOf".AsLocale("{0} / {1} users", users, max);
    public static LocaleText ClosesIn(int seconds) => "Worlds.Portal.ClosesIn".AsLocale("closes in {0} s", seconds);
    public static LocaleText ClosesInDropped(int seconds, string dropper)
        => "Worlds.Portal.ClosesInDropped".AsLocale("closes in {0} s · dropped by {1}", seconds, dropper);
    public static readonly LocaleText NothingToLink = "Worlds.Portal.NothingToLink".AsLocale("nothing to link to");
}
