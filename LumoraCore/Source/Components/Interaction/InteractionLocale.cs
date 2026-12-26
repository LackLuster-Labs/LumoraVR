// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Localization;

namespace Lumora.Core.Components.Interaction;

public static class InteractionLocale
{
    public static readonly LocaleText Destroy = "Menu.Held.Destroy".AsLocale("Destroy");
    public static readonly LocaleText Duplicate = "Menu.Held.Duplicate".AsLocale("Duplicate");
    public static readonly LocaleText SaveToInventory = "Menu.Held.Save".AsLocale("Save to Inventory");
    public static readonly LocaleText MakePackage = "Menu.Held.Package".AsLocale("Make a package");
    public static readonly LocaleText Share = "Menu.Held.Share".AsLocale("Share");
    public static readonly LocaleText SaveBlocked = "Menu.Held.SaveBlocked".AsLocale("Save Blocked");
    public static readonly LocaleText Protected = "Menu.Held.Protected".AsLocale("Protected");
    public static readonly LocaleText NotSaveable = "Menu.Held.NotSaveable".AsLocale("Not Saveable");
    public static readonly LocaleText EquipAvatar = "Menu.Held.EquipAvatar".AsLocale("Equip Avatar");
    public static LocaleText IntoNotThere(string folder) => "Menu.Held.IntoNotThere".AsLocale("Into Inventory, not {0}", folder);
    public static readonly LocaleText There = "Menu.Held.There".AsLocale("there");
    public static LocaleText Into(string place) => "Menu.Held.Into".AsLocale("Into {0}", place);

    public static readonly LocaleText Remove = "Menu.Item.Remove".AsLocale("Remove");
    public static LocaleText ItemOf(string user) => "Menu.Item.ItemOf".AsLocale("{0}'s item", user);
    public static readonly LocaleText SomeonesItem = "Menu.Item.Someones".AsLocale("Someone's item");

    public static readonly LocaleText CreateNew = "Menu.Tool.CreateNew".AsLocale("Create New");
    public static readonly LocaleText CreateNewDetail = "Menu.Tool.CreateNew.Detail".AsLocale("Shapes, lights, tools and more");
    public static readonly LocaleText UnequipTool = "Menu.Tool.Unequip".AsLocale("Unequip Tool");
    public static readonly LocaleText UnequipDetail = "Menu.Tool.Unequip.Detail".AsLocale("Puts it out of your hand");
    public static readonly LocaleText EquipTool = "Menu.Tool.Equip".AsLocale("Equip Tool");
    public static readonly LocaleText ToolsOffHere = "Menu.Tool.OffHere".AsLocale("Tools are off here");
    public static readonly LocaleText NotForRole = "Menu.Tool.NotForRole".AsLocale("Not for your role");
    public static LocaleText EquipQuestion(string tool) => "Menu.Tool.EquipQuestion".AsLocale("Equip {0}?", tool);

    public static readonly LocaleText ThatTool = "Tools.Notice.ThatTool".AsLocale("That tool");
    public static LocaleText ToolsOffIn(string mode) => "Tools.Notice.OffIn".AsLocale("Tools are off in {0} worlds", mode);
    public static LocaleText EventPutAway(string tool)
        => "Tools.Notice.EventPutAway".AsLocale("{0} stays put away. Nobody builds or edits an Event world, the host included.", tool);
    public static LocaleText SocialPutAway(string tool)
        => "Tools.Notice.SocialPutAway".AsLocale(
            "{0} stays put away. A Social world stays as it was built, for everyone, the host included. Your avatar and your own things still work.", tool);
    public static readonly LocaleText NotYourRole = "Tools.Notice.NotYourRole".AsLocale("Tools are not part of your role");
    public static LocaleText RolePutAway(string tool)
        => "Tools.Notice.RolePutAway".AsLocale("{0} stays put away. The host has not given your role tools in this world.", tool);

    public static readonly LocaleText Open = "ShareCard.Open".AsLocale("Open");
    public static readonly LocaleText AddToInventory = "ShareCard.AddToInventory".AsLocale("Add to inventory");
    public static readonly LocaleText PointToOpen = "ShareCard.PointToOpen".AsLocale("Point and press to open, or keep it.");
    public static readonly LocaleText Shared = "ShareCard.Shared".AsLocale("Shared");
    public static LocaleText SharedBy(string owner) => "ShareCard.SharedBy".AsLocale("Shared by {0}", owner);
    public static readonly LocaleText NoLink = "ShareCard.NoLink".AsLocale("This card has no link on it.");
    public static readonly LocaleText SignInToOpen = "ShareCard.SignInToOpen".AsLocale("Sign in to open shared things.");
    public static readonly LocaleText Opening = "ShareCard.Opening".AsLocale("Opening…");
    public static readonly LocaleText OpenInInventory = "ShareCard.OpenInInventory".AsLocale("Open in your inventory.");
    public static readonly LocaleText OpeningWorld = "ShareCard.OpeningWorld".AsLocale("Opening the world…");
    public static readonly LocaleText ComingOut = "ShareCard.ComingOut".AsLocale("Coming out in front of you…");
    public static readonly LocaleText SignInToKeep = "ShareCard.SignInToKeep".AsLocale("Sign in to keep shared things.");
    public static readonly LocaleText YoursAlready = "ShareCard.YoursAlready".AsLocale("This is yours already.");
    public static readonly LocaleText Adding = "ShareCard.Adding".AsLocale("Adding…");
    public static LocaleText AddedAtTop(string message) => "ShareCard.AddedAtTop".AsLocale("{0} It sits at the top.", message);
    public static readonly LocaleText NoBringing = "ShareCard.NoBringing".AsLocale("this world does not let you bring things in");
    public static readonly LocaleText StillSigningIn = "ShareCard.StillSigningIn".AsLocale("still signing in");
}
