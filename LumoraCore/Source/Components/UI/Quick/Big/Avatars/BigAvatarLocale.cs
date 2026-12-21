// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Localization;

namespace Lumora.Core.Components.UI;

internal static class BigAvatarLocale
{
    public static readonly LocaleText ListWorn = "Big.Avatars.List.Worn".AsLocale("What I'm wearing");
    public static readonly LocaleText ListAll = "Big.Avatars.List.All".AsLocale("All my avatars");
    public static readonly LocaleText ListShared = "Big.Avatars.List.Shared".AsLocale("Shared with me");
    public static readonly LocaleText ListLibrary = "Big.Avatars.List.Library".AsLocale("From Lumora");

    public static readonly LocaleText AllLine = "Big.Avatars.All.Line".AsLocale("Press Wear to put one on, or its picture to see more");
    public static readonly LocaleText SharedLine = "Big.Avatars.Shared.Line".AsLocale("Avatars other people let you wear");
    public static readonly LocaleText LibraryLine = "Big.Avatars.Library.Line".AsLocale("Free for everyone to wear");
    public static readonly LocaleText Search = "Big.Avatars.Search".AsLocale("Search avatars");
    public static LocaleText Results(string typed) => "Big.Avatars.Results".AsLocale("Results for \"{0}\"", typed);

    public static readonly LocaleText SignedOut = "Big.Avatars.SignedOut".AsLocale("Sign in to see your avatars.");
    public static readonly LocaleText Loading = "Big.Avatars.Loading".AsLocale("Looking for your avatars...");
    public static readonly LocaleText Offline = "Big.Avatars.Offline".AsLocale("Your avatars can't be reached right now.");
    public static readonly LocaleText TryAgain = "Big.Avatars.TryAgain".AsLocale("Try again");
    public static readonly LocaleText Empty = "Big.Avatars.Empty".AsLocale("You have no avatars yet. Save one you are wearing and it shows up here.");
    public static readonly LocaleText SharedEmpty = "Big.Avatars.Shared.Empty".AsLocale("Nobody has shared an avatar with you yet.");
    public static LocaleText NoMatch(string typed) => "Big.Avatars.NoMatch".AsLocale("No avatar is called \"{0}\".", typed);

    public static readonly LocaleText Wear = "Big.Avatars.Wear".AsLocale("Wear");
    public static readonly LocaleText Wearing = "Big.Avatars.Wearing".AsLocale("Wearing");
    public static readonly LocaleText StartsTip = "Big.Avatars.Starts.Tip".AsLocale("You start with this one");
    public static LocaleText From(string name) => "Big.Avatars.From".AsLocale("from {0}", name);
    public static readonly LocaleText SavedToday = "Big.Avatars.Saved.Today".AsLocale("Saved today");
    public static readonly LocaleText SavedYesterday = "Big.Avatars.Saved.Yesterday".AsLocale("Saved yesterday");
    public static LocaleText SavedDays(int days) => "Big.Avatars.Saved.Days".AsLocale("Saved {0} days ago", days);
    public static LocaleText SavedOn(string date) => "Big.Avatars.Saved.On".AsLocale("Saved {0}", date);

    public static readonly LocaleText WearHead = "Big.Avatars.Page.Wear".AsLocale("Wear it");
    public static readonly LocaleText WearLine = "Big.Avatars.Page.Wear.Line".AsLocale("Everyone in this world sees you as this.");
    public static readonly LocaleText WornHead = "Big.Avatars.Page.Worn".AsLocale("You're wearing this");
    public static readonly LocaleText WornLine = "Big.Avatars.Page.Worn.Line".AsLocale("Everyone in this world sees you like this.");
    public static readonly LocaleText ToControls = "Big.Avatars.Page.Controls".AsLocale("Its controls");
    public static readonly LocaleText About = "Big.Avatars.Page.About".AsLocale("Good to know");
    public static readonly LocaleText AboutSaved = "Big.Avatars.Page.Saved".AsLocale("Saved");
    public static readonly LocaleText AboutSize = "Big.Avatars.Page.Size".AsLocale("Size");
    public static readonly LocaleText AboutFolder = "Big.Avatars.Page.Folder".AsLocale("In folder");
    public static readonly LocaleText AboutFrom = "Big.Avatars.Page.From".AsLocale("From");
    public static readonly LocaleText Lumora = "Big.Avatars.Page.Lumora".AsLocale("Lumora");
    public static readonly LocaleText WhoHead = "Big.Avatars.Page.Who".AsLocale("Who can have it");
    public static readonly LocaleText OnlyYou = "Big.Avatars.Page.OnlyYou".AsLocale("Only you");
    public static LocaleText YouAnd(int others)
        => "Big.Avatars.Page.YouAnd".AsLocale("{0, plural, one {You and # other} other {You and # others}}", others);
    public static readonly LocaleText Anyone = "Big.Avatars.Page.Anyone".AsLocale("Anyone who has the link");
    public static readonly LocaleText Share = "Big.Avatars.Share".AsLocale("Share");

    public static readonly LocaleText Start = "Big.Avatars.Start".AsLocale("Start with this one");
    public static readonly LocaleText Starts = "Big.Avatars.Starts".AsLocale("You start with this one");
    public static LocaleText StartSet(string name) => "Big.Avatars.Start.Set".AsLocale("You wear \"{0}\" whenever you arrive in a world.", name);
    public static LocaleText StartCleared(string name) => "Big.Avatars.Start.Cleared".AsLocale("You no longer start with \"{0}\".", name);
    public static readonly LocaleText Pin = "Big.Avatars.Pin".AsLocale("Put on my Quick Menu");
    public static readonly LocaleText Unpin = "Big.Avatars.Unpin".AsLocale("Take off my Quick Menu");
    public static LocaleText Pinned(string name) => "Big.Avatars.Pinned".AsLocale("\"{0}\" is on your Quick Menu now.", name);
    public static LocaleText Unpinned(string name) => "Big.Avatars.Unpinned".AsLocale("\"{0}\" is off your Quick Menu.", name);
    public static readonly LocaleText Rename = "Big.Avatars.Rename".AsLocale("Rename");
    public static LocaleText RenameTitle(string name) => "Big.Avatars.Rename.Title".AsLocale("Rename \"{0}\"", name);
    public static readonly LocaleText RenameHint = "Big.Avatars.Rename.Hint".AsLocale("A new name");
    public static readonly LocaleText More = "Big.Avatars.More".AsLocale("More");
    public static readonly LocaleText ShareFriend = "Big.Avatars.More.Share".AsLocale("Share with a friend");
    public static readonly LocaleText Delete = "Big.Avatars.More.Delete".AsLocale("Delete");
    public static readonly LocaleText TakeOut = "Big.Avatars.More.TakeOut".AsLocale("Take it off my list");
    public static LocaleText DeleteTitle(string name) => "Big.Avatars.Delete.Title".AsLocale("Delete \"{0}\"?", name);
    public static readonly LocaleText DeleteText = "Big.Avatars.Delete.Text".AsLocale("It is gone from your inventory for good.");
    public static readonly LocaleText DeleteWorn = "Big.Avatars.Delete.Worn".AsLocale("It is gone from your inventory for good. You keep it on until you change.");
    public static LocaleText TakeOutTitle(string name) => "Big.Avatars.TakeOut.Title".AsLocale("Take \"{0}\" off your list?", name);
    public static LocaleText TakeOutText(string owner) => "Big.Avatars.TakeOut.Text".AsLocale("{0} still has it and can share it with you again.", owner);
    public static readonly LocaleText Working = "Big.Avatars.Working".AsLocale("One moment...");

    public static LocaleText ShareTitle(string name) => "Big.Avatars.Share.Title".AsLocale("Who can have \"{0}\"", name);
    public static readonly LocaleText ShareLine = "Big.Avatars.Share.Line".AsLocale("They can wear it and keep it in their list. Take it back any time.");
    public static readonly LocaleText ShareSearch = "Big.Avatars.Share.Search".AsLocale("Find a friend");
    public static readonly LocaleText ShareLink = "Big.Avatars.Share.Link".AsLocale("Anyone who has the link");
    public static readonly LocaleText ShareLinkLine = "Big.Avatars.Share.Link.Line".AsLocale("Turn it on, copy the link and send it to whoever you like");
    public static readonly LocaleText ShareCopy = "Big.Avatars.Share.Copy".AsLocale("Copy link");
    public static readonly LocaleText ShareCopied = "Big.Avatars.Share.Copied".AsLocale("The link is on your clipboard.");
    public static readonly LocaleText Give = "Big.Avatars.Share.Give".AsLocale("Give");
    public static readonly LocaleText TakeBack = "Big.Avatars.Share.TakeBack".AsLocale("Take back");
    public static readonly LocaleText Has = "Big.Avatars.Share.Has".AsLocale("Has it");
    public static readonly LocaleText HasNot = "Big.Avatars.Share.HasNot".AsLocale("Does not have it");
    public static readonly LocaleText Asked = "Big.Avatars.Share.Asked".AsLocale("Has not answered yet");
    public static readonly LocaleText SaidNo = "Big.Avatars.Share.SaidNo".AsLocale("Did not take it");
    public static readonly LocaleText GroupHas = "Big.Avatars.Share.Group".AsLocale("A group you shared it with");
    public static readonly LocaleText NoFriends = "Big.Avatars.Share.NoFriends".AsLocale("Friends you add show up here.");
    public static LocaleText NoFriendMatch(string typed) => "Big.Avatars.Share.NoMatch".AsLocale("No friend is called \"{0}\".", typed);

    public static readonly LocaleText WornNow = "Big.Avatars.Worn.Now".AsLocale("You're wearing this now");
    public static readonly LocaleText PlainName = "Big.Avatars.Worn.Plain".AsLocale("The plain look");
    public static readonly LocaleText PlainLine = "Big.Avatars.Worn.Plain.Line".AsLocale("Pick an avatar to look like someone");
    public static readonly LocaleText ItsPage = "Big.Avatars.Worn.Page".AsLocale("About this avatar");
    public static readonly LocaleText Keep = "Big.Avatars.Worn.Keep".AsLocale("Save to my avatars");
    public static readonly LocaleText Keeping = "Big.Avatars.Worn.Keeping".AsLocale("Saving it to your avatars...");
    public static readonly LocaleText SaveChanges = "Big.Avatars.Worn.Save".AsLocale("Save changes");
    public static readonly LocaleText SavingChanges = "Big.Avatars.Worn.Saving".AsLocale("Saving your changes...");
    public static readonly LocaleText Pick = "Big.Avatars.Worn.Pick".AsLocale("Pick an avatar");
    public static readonly LocaleText TakeOff = "Big.Avatars.Worn.TakeOff".AsLocale("Take it off");
    public static readonly LocaleText Fit = "Big.Avatars.Worn.Fit".AsLocale("Does it fit?");
    public static LocaleText Height(string height) => "Big.Avatars.Worn.Height".AsLocale("Your height is {0}", height);
    public static readonly LocaleText HeightLine = "Big.Avatars.Worn.Height.Line".AsLocale("Feet floating or sunk into the floor? Set how tall you really are.");
    public static readonly LocaleText HeightSet = "Big.Avatars.Worn.Height.Set".AsLocale("Set height");
    public static readonly LocaleText SizeNormal = "Big.Avatars.Worn.Size".AsLocale("You are your normal size");
    public static LocaleText SizeTimes(string times) => "Big.Avatars.Worn.Size.Times".AsLocale("You are {0} times your normal size", times);
    public static LocaleText SizeLocked(string times) => "Big.Avatars.Worn.Size.Locked".AsLocale("You are {0} times your normal size, locked", times);
    public static readonly LocaleText SizeLine = "Big.Avatars.Worn.Size.Line".AsLocale("Made yourself bigger or smaller? This puts it back.");
    public static readonly LocaleText SizeReset = "Big.Avatars.Worn.Size.Reset".AsLocale("Normal size");
    public static readonly LocaleText Controls = "Big.Avatars.Worn.Controls".AsLocale("Its controls");
    public static readonly LocaleText NoControls = "Big.Avatars.Worn.NoControls".AsLocale("This avatar has no controls of its own.");
    public static readonly LocaleText PlainControls = "Big.Avatars.Worn.PlainControls".AsLocale("Some avatars have clothes, colours and faces you can change. They show up here.");
}
