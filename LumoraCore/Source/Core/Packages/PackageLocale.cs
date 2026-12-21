// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Localization;

namespace Lumora.Core.Packages;

public static class PackageLocale
{
    public static readonly LocaleText RefusedTitle = LocaleText.Keyed("Package.Refused.Title", "You can't package this");
    public static readonly LocaleText SignIn = LocaleText.Keyed("Package.Refused.SignIn", "Sign in first. A package is signed by the account that makes it.");
    public static readonly LocaleText NothingThere = LocaleText.Keyed("Package.Refused.Nothing", "There's nothing here to package.");
    public static readonly LocaleText SomeoneInside = LocaleText.Keyed("Package.Refused.Person", "Someone is sitting in it or wearing it.");
    public static readonly LocaleText Marked = LocaleText.Keyed("Package.Refused.Marked", "Whoever owns this has marked it as not to be taken.");
    public static LocaleText BroughtBy(string part, string who) => LocaleText.Keyed("Package.Refused.BroughtBy", "\"{0}\" was brought in by {1}. Only things that are yours can go in.", part, who);
    public static LocaleText BroughtByGone(string part) => LocaleText.Keyed("Package.Refused.BroughtByGone", "\"{0}\" belongs to someone who has left. Only things that are yours can go in.", part);
    public static LocaleText WorldPart(string part) => LocaleText.Keyed("Package.Refused.WorldPart", "\"{0}\" is part of this world. Only things that are yours can go in.", part);
    public static LocaleText MadeBy(string who) => LocaleText.Keyed("Package.Refused.MadeBy", "This came out of a locked package by {0}. You can use it, but only they can package it.", who);

    public static LocaleText Missing(int count, string names) => LocaleText.Keyed("Package.Export.Missing", "{0} of its files aren't on this machine, so nothing was written: {1}", count, names);
    public static readonly LocaleText NotSigned = LocaleText.Keyed("Package.Export.NotSigned", "The package couldn't be signed. Check you're online and try again.");
    public static LocaleText Failed(string why) => LocaleText.Keyed("Package.Export.Failed", "The package couldn't be written: {0}", why);

    public static readonly LocaleText OpeningTitle = LocaleText.Keyed("Package.Open.Opening", "Opening a package");
    public static readonly LocaleText OpenFailedTitle = LocaleText.Keyed("Package.Open.Failed", "Couldn't open this package");
    public static readonly LocaleText NotPlaced = LocaleText.Keyed("Package.Open.NotPlaced", "It was read, but it couldn't be put in this world.");
    public static LocaleText Opened(string name) => LocaleText.Keyed("Package.Open.Opened", "Opened {0}", name);
    public static LocaleText SignedBy(string who) => LocaleText.Keyed("Package.Open.SignedBy", "Signed by {0}.", who);
    public static LocaleText MakerUnknown(string who) => LocaleText.Keyed("Package.Open.MakerUnknown", "It says it's by {0}, but that couldn't be checked right now.", who);
    public static readonly LocaleText NotAPackage = LocaleText.Keyed("Package.Open.NotOne", "This isn't a whole Lumora package. It may not have finished downloading.");
    public static readonly LocaleText Newer = LocaleText.Keyed("Package.Open.Newer", "This package was made with a newer version of Lumora. Update to open it.");
    public static readonly LocaleText Changed = LocaleText.Keyed("Package.Open.Changed", "This package was changed after it was made, so it won't open.");
    public static readonly LocaleText Damaged = LocaleText.Keyed("Package.Open.Damaged", "Part of this package is damaged. Try downloading it again.");
    public static readonly LocaleText NoRoom = LocaleText.Keyed("Package.Open.NoRoom", "One of its files couldn't be stored on this machine.");
    public static readonly LocaleText WrongKey = LocaleText.Keyed("Package.Open.WrongKey", "That key doesn't open this package.");
    public static readonly LocaleText Mistyped = LocaleText.Keyed("Package.Open.Mistyped", "That isn't a whole key. Check it for a missing or wrong letter.");
}
