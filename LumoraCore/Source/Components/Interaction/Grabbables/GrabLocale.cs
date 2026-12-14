// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Localization;

namespace Lumora.Core.Components.Interaction;

public static class GrabLocale
{
    public static readonly LocaleText None = "Inspector.Grab.None".AsLocale("none");
    public static readonly LocaleText Nobody = "Inspector.Grab.Nobody".AsLocale("nobody");
    public static readonly LocaleText Yes = "Inspector.Grab.Yes".AsLocale("yes");
    public static readonly LocaleText No = "Inspector.Grab.No".AsLocale("no");
    public static readonly LocaleText Off = "Inspector.Grab.Off".AsLocale("off");
    public static readonly LocaleText Idle = "Inspector.Grab.Idle".AsLocale("idle");
    public static readonly LocaleText State = "Inspector.Grab.State".AsLocale("State");
    public static readonly LocaleText Reach = "Inspector.Grab.Reach".AsLocale("Reach");
    public static readonly LocaleText Carrier = "Inspector.Grab.Carrier".AsLocale("Carrier");
    public static readonly LocaleText WorldRoot = "Inspector.Grab.WorldRoot".AsLocale("world top level");

    public static readonly LocaleText Holder = "Inspector.Grab.Holder".AsLocale("Holder");
    public static readonly LocaleText User = "Inspector.Grab.User".AsLocale("User");
    public static readonly LocaleText LocalHand = "Inspector.Grab.LocalHand".AsLocale("Local hand");

    public static readonly LocaleText Moves = "Inspector.Grab.Moves".AsLocale("Moves");
    public static readonly LocaleText Nothing = "Inspector.Grab.Nothing".AsLocale("nothing");
    public static readonly LocaleText FilesUnder = "Inspector.Grab.FilesUnder".AsLocale("Files under");
    public static readonly LocaleText LastRelease = "Inspector.Grab.LastRelease".AsLocale("Last release");
    public static readonly LocaleText Regrabbed = "Inspector.Grab.Regrabbed".AsLocale("regrabbed");
    public static readonly LocaleText LeftInSocket = "Inspector.Grab.LeftInSocket".AsLocale("left in socket");
    public static LocaleText LeftUnder(string parent) => "Inspector.Grab.LeftUnder".AsLocale("left under {0}", parent);
    public static readonly LocaleText World = "Inspector.Grab.World".AsLocale("world");
    public static readonly LocaleText AlreadyThere = "Inspector.Grab.AlreadyThere".AsLocale("already there");
    public static readonly LocaleText Blocked = "Inspector.Grab.Blocked".AsLocale("blocked");
    public static LocaleText FiledUnder(string parent) => "Inspector.Grab.FiledUnder".AsLocale("filed under {0}", parent);

    public static readonly LocaleText Blocking = "Inspector.Grab.Blocking".AsLocale("blocking");
    public static readonly LocaleText WholeSubtree = "Inspector.Grab.WholeSubtree".AsLocale("whole subtree");
    public static LocaleText LevelsDown(int levels)
        => "Inspector.Grab.LevelsDown".AsLocale("{0, plural, one {# level down} other {# levels down}}", levels);

    public static readonly LocaleText SlotRow = "Inspector.Grab.Slot".AsLocale("Slot");
    public static readonly LocaleText NoSlot = "Inspector.Grab.NoSlot".AsLocale("no slot");
    public static readonly LocaleText ProtectedSlot = "Inspector.Grab.ProtectedSlot".AsLocale("protected slot, cannot block");
    public static readonly LocaleText InSaves = "Inspector.Grab.InSaves".AsLocale("in saves");
    public static readonly LocaleText OutOfSaves = "Inspector.Grab.OutOfSaves".AsLocale("out of saves");
    public static readonly LocaleText Reason = "Inspector.Grab.Reason".AsLocale("Reason");
    public static readonly LocaleText NotBlocking = "Inspector.Grab.NotBlocking".AsLocale("not blocking");
    public static readonly LocaleText Always = "Inspector.Grab.Always".AsLocale("always");
    public static readonly LocaleText Held = "Inspector.Grab.Held".AsLocale("held");
    public static readonly LocaleText Inventory = "Inspector.Grab.Inventory".AsLocale("Inventory");
    public static readonly LocaleText Refused = "Inspector.Grab.Refused".AsLocale("refused");
    public static readonly LocaleText Allowed = "Inspector.Grab.Allowed".AsLocale("allowed");

    public static readonly LocaleText Template = "Inspector.Grab.Template".AsLocale("Template");
    public static readonly LocaleText LiveCopies = "Inspector.Grab.LiveCopies".AsLocale("Live copies");
    public static readonly LocaleText GoesTo = "Inspector.Grab.GoesTo".AsLocale("Goes to");
    public static readonly LocaleText Ready = "Inspector.Grab.Ready".AsLocale("ready");
    public static readonly LocaleText Disabled = "Inspector.Grab.Disabled".AsLocale("disabled");
    public static readonly LocaleText NoWorld = "Inspector.Grab.NoWorld".AsLocale("no world");
    public static readonly LocaleText SpawningOff = "Inspector.Grab.SpawningOff".AsLocale("spawning is off in this world");
    public static readonly LocaleText MayNotSpawn = "Inspector.Grab.MayNotSpawn".AsLocale("you may not spawn items in this world");
    public static readonly LocaleText NoTemplate = "Inspector.Grab.NoTemplate".AsLocale("no template");
    public static readonly LocaleText NoGrabbable = "Inspector.Grab.NoGrabbable".AsLocale("template has no grabbable");
    public static LocaleText LimitReached(int max) => "Inspector.Grab.LimitReached".AsLocale("limit reached ({0})", max);

    public static readonly LocaleText Dispenser = "Inspector.Grab.Dispenser".AsLocale("Dispenser");
    public static readonly LocaleText Orphaned = "Inspector.Grab.Orphaned".AsLocale("orphaned");
    public static readonly LocaleText Counted = "Inspector.Grab.Counted".AsLocale("Counted");
    public static readonly LocaleText PutBack = "Inspector.Grab.PutBack".AsLocale("Put-back");
    public static readonly LocaleText NotApplicable = "Inspector.Grab.NotApplicable".AsLocale("n/a");
    public static LocaleText Within(float metres) => "Inspector.Grab.Within".AsLocale("within {0:0.##} m", metres);

    public static readonly LocaleText Home = "Inspector.Grab.Home".AsLocale("Home");
    public static readonly LocaleText SameParent = "Inspector.Grab.SameParent".AsLocale("same parent");
    public static readonly LocaleText Captured = "Inspector.Grab.Captured".AsLocale("Captured");
    public static readonly LocaleText NotYet = "Inspector.Grab.NotYet".AsLocale("not yet");
    public static readonly LocaleText GlidingHome = "Inspector.Grab.GlidingHome".AsLocale("gliding home");
    public static readonly LocaleText Origin = "Inspector.Grab.Origin".AsLocale("Origin");

    public static readonly LocaleText Holding = "Inspector.Grab.Holding".AsLocale("Holding");
    public static readonly LocaleText Empty = "Inspector.Grab.Empty".AsLocale("empty");
    public static LocaleText WorldMetres(float metres) => "Inspector.Grab.WorldMetres".AsLocale("{0:0.###} m world", metres);
    public static readonly LocaleText Accepts = "Inspector.Grab.Accepts".AsLocale("Accepts");
    public static readonly LocaleText AnyTool = "Inspector.Grab.AnyTool".AsLocale("any tool");
    public static LocaleText Tags(int count) => "Inspector.Grab.Tags".AsLocale("{0, plural, one {# tag} other {# tags}}", count);
    public static readonly LocaleText OnGrab = "Inspector.Grab.OnGrab".AsLocale("On grab");
    public static readonly LocaleText EquipsToHand = "Inspector.Grab.EquipsToHand".AsLocale("equips to hand");
    public static readonly LocaleText Carried = "Inspector.Grab.Carried".AsLocale("carried");
}
