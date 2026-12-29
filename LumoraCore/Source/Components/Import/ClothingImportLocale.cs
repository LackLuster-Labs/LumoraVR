// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Localization;

namespace Lumora.Core.Components.Import;

public static class ClothingImportLocale
{
    public static readonly LocaleText Title = "Import.Clothing.Title".AsLocale("Clothing");
    public static LocaleText IntroSkeleton(int pieces) => "Import.Clothing.IntroSkeleton".AsLocale(
        "It came with {0, plural, one {# piece} other {# pieces}} on its own skeleton, so no bones to link. Its menu already switches them and they keep those switches. Set what it starts in.",
        pieces);
    public static LocaleText Intro(int pieces) => "Import.Clothing.Intro".AsLocale(
        "It came with {0, plural, one {# piece} other {# pieces}}. Its menu already switches them and they keep those switches. Set what it starts in.",
        pieces);
    public static LocaleText SwitchedIn(string folder) => "Import.Clothing.SwitchedIn".AsLocale("Switched in {0}", folder);
    public static readonly LocaleText SwitchedInMenu = "Import.Clothing.SwitchedInMenu".AsLocale("Switched in its menu");
    public static LocaleText Pieces(int count) => "Import.Clothing.Pieces".AsLocale("{0, plural, one {# piece} other {# pieces}}", count);
    public static LocaleText Meshes(int count) => "Import.Clothing.Meshes".AsLocale("{0, plural, one {# mesh} other {# meshes}}", count);
    public static readonly LocaleText PartOfBody = "Import.Clothing.PartOfBody".AsLocale("Part of the body");
    public static readonly LocaleText NothingSwitches = "Import.Clothing.NothingSwitches".AsLocale("Nothing switches these, open one to give it a switch");

    public static readonly LocaleText OwnSwitch = "Import.Clothing.OwnSwitch".AsLocale("Own switch");
    public static LocaleText ComesWith(string piece) => "Import.Clothing.ComesWith".AsLocale("Comes on with {0} off", piece);
    public static readonly LocaleText NoSwitch = "Import.Clothing.NoSwitch".AsLocale("No switch");
    public static LocaleText FollowsShapes(int count) => "Import.Clothing.FollowsShapes".AsLocale(
        "follows {0, plural, one {# body shape} other {# body shapes}}", count);
    public static LocaleText FollowsOf(int follows, int shared) => "Import.Clothing.FollowsOf".AsLocale(
        "follows {0} of {1, plural, one {# body shape} other {# body shapes}}", follows, shared);
    public static readonly LocaleText NoShapes = "Import.Clothing.NoShapes".AsLocale("no shapes to follow");

    public static LocaleText OnBodySkeleton(string mesh) => "Import.Clothing.OnBodySkeleton".AsLocale(
        "Mesh {0}, drawn on the body's own skeleton, nothing to link.", mesh);
    public static LocaleText OwnSkeleton(string mesh) => "Import.Clothing.OwnSkeleton".AsLocale("Mesh {0}, on its own skeleton.", mesh);
    public static LocaleText Rigid(string bone) => "Import.Clothing.Rigid".AsLocale("A rigid mesh, it moves with {0}.", bone);
    public static readonly LocaleText FollowsBody = "Import.Clothing.FollowsBody".AsLocale("Follows the body");
    public static LocaleText Shapes(int count) => "Import.Clothing.Shapes".AsLocale("{0, plural, one {# shape} other {# shapes}}", count);
    public static LocaleText Moved(string body) => "Import.Clothing.Moved".AsLocale("Green ones move with {0} through its own menu.", body);
    public static LocaleText Linked(string body) => "Import.Clothing.Linked".AsLocale(
        "Purple ones are linked to {0}, anything that moves them there moves them here.", body);
    public static LocaleText Loose(string body) => "Import.Clothing.Loose".AsLocale(
        "Grey ones share a name with {0} but nothing moves them with it.", body);
    public static readonly LocaleText SharesNone = "Import.Clothing.SharesNone".AsLocale("It shares no shape names with the body.");
    public static readonly LocaleText OwnShapes = "Import.Clothing.OwnShapes".AsLocale("Its own shapes");
    public static readonly LocaleText Menu = "Import.Clothing.Menu".AsLocale("Menu");
    public static readonly LocaleText StartsOn = "Import.Clothing.StartsOn".AsLocale("Starts on");
    public static LocaleText ItsSwitch(string path) => "Import.Clothing.ItsSwitch".AsLocale("Its own switch, {0}", path);
    public static readonly LocaleText GetsSwitch = "Import.Clothing.GetsSwitch".AsLocale("No switch yet, turning it off gives it one in Clothing");
    public static readonly LocaleText LeaveOut = "Import.Clothing.LeaveOut".AsLocale("Leave it out");
    public static readonly LocaleText Done = "Import.Clothing.Done".AsLocale("Done");

    public static readonly LocaleText Rides = "Import.Clothing.Rides".AsLocale("Rides on a bone");
    public static LocaleText BonesOnBody(int count) => "Import.Clothing.BonesOnBody".AsLocale("{0, plural, one {# bone on the body} other {# bones on the body}}", count);
    public static readonly LocaleText NotOnBody = "Import.Clothing.NotOnBody".AsLocale("Not on the body's bones");
    public static LocaleText ShapeMissing(string shape, int more) => "Import.Clothing.ShapeMissing".AsLocale(
        "{1, plural, =0 {{0} isn't on this body, that shape stays put} other {{0} and # more aren't on this body, they stay put}}", shape, more);
    public static readonly LocaleText NoBodyBones = "Import.Clothing.NoBodyBones".AsLocale("None of its bones found one on the body");
    public static LocaleText WentOnto(int count, string avatar) => "Import.Clothing.WentOnto".AsLocale(
        "{0} of its bones went onto {1}'s, the body moves it.", count, avatar);
    public static LocaleText NoneOnto(string avatar) => "Import.Clothing.NoneOnto".AsLocale("None of its bones found one on {0}, it stays where it was made.", avatar);
    public static readonly LocaleText Bones = "Import.Clothing.Bones".AsLocale("Bones");
    public static readonly LocaleText RideAlong = "Import.Clothing.RideAlong".AsLocale("Its own bones ride along under the nearest body bone:");
    public static LocaleText NotOnThisBody(string body) => "Import.Clothing.NotOnThisBody".AsLocale("{0} has none of these, so they stay as they are:", body);
    public static readonly LocaleText NotOnThisBodyAny = "Import.Clothing.NotOnThisBodyAny".AsLocale("This body has none of these, so they stay as they are:");

    public static readonly LocaleText ForAvatar = "Import.Clothing.ForAvatar".AsLocale("Clothing");
    public static LocaleText MadeFor(string links) => "Import.Clothing.MadeFor".AsLocale("Made to go on an avatar: it links its bones onto {0}.", links);
    public static LocaleText MadeForFollows(string links, string meshes) => "Import.Clothing.MadeForFollows".AsLocale(
        "Made to go on an avatar: it links its bones onto {0} and follows shapes on {1}.", links, meshes);
    public static readonly LocaleText ByNames = "Import.Clothing.ByNames".AsLocale("Its bones carry body names, it links onto an avatar's bones by name.");
    public static LocaleText PullsIn(int count, string names) => "Import.Clothing.PullsIn".AsLocale(
        "While it's on it pulls {0, plural, one {# body shape} other {# body shapes}} in so skin stays under it: {1}", count, names);
    public static readonly LocaleText PutItOn = "Import.Clothing.PutItOn".AsLocale("Put it on");
    public static readonly LocaleText OnMe = "Import.Clothing.OnMe".AsLocale("On me");
    public static LocaleText WornNow(string avatar) => "Import.Clothing.WornNow".AsLocale("{0}, worn now", avatar);
    public static LocaleText WornNowFit(string avatar, int found, int total) => "Import.Clothing.WornNowFit".AsLocale(
        "{0}, worn now · {1} of {2, plural, one {# bone} other {# bones}} found", avatar, found, total);
    public static readonly LocaleText NotWearing = "Import.Clothing.NotWearing".AsLocale("You're not wearing an avatar here");
    public static readonly LocaleText StandingHere = "Import.Clothing.StandingHere".AsLocale("On an avatar standing here");
    public static LocaleText InThisWorld(int count) => "Import.Clothing.InThisWorld".AsLocale("{0, plural, =0 {None of yours in this world} one {# in this world} other {# in this world}}", count);
    public static readonly LocaleText OnSaved = "Import.Clothing.OnSaved".AsLocale("On a saved avatar");
    public static readonly LocaleText FromInventory = "Import.Clothing.FromInventory".AsLocale("From your inventory, it loads in front of you");
    public static readonly LocaleText InWorld = "Import.Clothing.InWorld".AsLocale("In this world");
    public static LocaleText Fit(int found, int total) => "Import.Clothing.Fit".AsLocale("{0} of {1, plural, one {# bone} other {# bones}} found", found, total);
    public static readonly LocaleText Yours = "Import.Clothing.Yours".AsLocale("Yours, standing here");
    public static LocaleText WornBy(string name) => "Import.Clothing.WornBy".AsLocale("Worn by {0}, only yours take clothing here", name);
    public static LocaleText BroughtBy(string name) => "Import.Clothing.BroughtBy".AsLocale("Brought by {0}, only yours take clothing here", name);
    public static LocaleText ProtectedBy(string name) => "Import.Clothing.ProtectedBy".AsLocale("Protected by {0}, only they can add to it", name);
    public static readonly LocaleText NoAddedParts = "Import.Clothing.NoAddedParts".AsLocale("From the Market, it doesn't take added parts");
    public static readonly LocaleText TakesParts = "Import.Clothing.TakesParts".AsLocale("From the Market, it takes parts you add");
    public static readonly LocaleText Theirs = "Import.Clothing.Theirs".AsLocale("Theirs");
    public static readonly LocaleText Locked = "Import.Clothing.Locked".AsLocale("Locked");
    public static readonly LocaleText Market = "Import.Clothing.Market".AsLocale("Market");
    public static readonly LocaleText NoneHere = "Import.Clothing.NoneHere".AsLocale("No avatars standing in this world.");
    public static readonly LocaleText SavedAvatars = "Import.Clothing.SavedAvatars".AsLocale("Saved avatars");
    public static readonly LocaleText Loading = "Import.Clothing.Loading".AsLocale("Loading...");
    public static readonly LocaleText NoSavedAvatars = "Import.Clothing.NoSavedAvatars".AsLocale("No avatars in this folder.");
    public static readonly LocaleText Up = "Import.Clothing.Up".AsLocale("Up a folder");
    public static LocaleText Fetching(string name) => "Import.Clothing.Fetching".AsLocale("Bringing {0} out of your inventory...", name);
    public static LocaleText PuttingOn(string set, string avatar) => "Import.Clothing.PuttingOn".AsLocale("Putting {0} on {1}...", set, avatar);
    public static LocaleText IsOn(string set, string avatar) => "Import.Clothing.IsOn".AsLocale("{0} is on {1}", set, avatar);
    public static LocaleText OnWorn(string folder) => "Import.Clothing.OnWorn".AsLocale("On the avatar you're wearing. Its switches are in your menu under {0}.", folder);
    public static LocaleText OnStanding(string folder) => "Import.Clothing.OnStanding".AsLocale("On the avatar standing here. Its switches are in its menu under {0}.", folder);
    public static readonly LocaleText KeepIt = "Import.Clothing.KeepIt".AsLocale("Keep it");
    public static LocaleText KeepText(string avatar) => "Import.Clothing.KeepText".AsLocale(
        "It's on {0} for this session. Save the avatar to keep it, or take the set off again.", avatar);
    public static readonly LocaleText UpdateSaved = "Import.Clothing.UpdateSaved".AsLocale("Update saved avatar");
    public static readonly LocaleText SaveAvatar = "Import.Clothing.SaveAvatar".AsLocale("Save avatar");
    public static readonly LocaleText SaveNew = "Import.Clothing.SaveNew".AsLocale("Save as new");
    public static readonly LocaleText TakeOff = "Import.Clothing.TakeOff".AsLocale("Take the set off");
    public static readonly LocaleText Saving = "Import.Clothing.Saving".AsLocale("Saving the avatar...");
    public static readonly LocaleText NothingWent = "Import.Clothing.NothingWent".AsLocale("Nothing of it went on, it was taken off again.");
    public static readonly LocaleText AddPackage = "Import.Clothing.AddPackage".AsLocale("Add clothing package");
    public static readonly LocaleText AddHint = "Import.Clothing.AddHint".AsLocale("Got clothing for it? Bring its package in and pick this avatar.");
    public static readonly LocaleText NoClothingIn = "Import.Clothing.NoClothingIn".AsLocale("That package holds no clothing for an avatar.");
}
