// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Localization;

namespace Lumora.Core.Components.UI;

internal static class BigHomeLocale
{
    public static LocaleText Hello(string name) => "Quick.Big.Home.Hello".AsLocale("Hi {0}", name);
    public static readonly LocaleText HelloThere = "Quick.Big.Home.HelloThere".AsLocale("Hi there");
    public static readonly LocaleText Welcome = "Quick.Big.Home.Welcome".AsLocale("Hi, welcome to Lumora");
    public static readonly LocaleText SignInWords = "Quick.Big.Home.SignIn".AsLocale("Sign in to see your friends, your messages and the places you were. You can look around without an account too.");

    // these come right after a number, like 3 friends online
    public static readonly LocaleText FriendOnline = "Quick.Big.Home.Count.Friend".AsLocale("friend online");
    public static readonly LocaleText FriendsOn = "Quick.Big.Home.Count.Friends".AsLocale("friends online");
    public static readonly LocaleText NewMessage = "Quick.Big.Home.Count.Message".AsLocale("new message");
    public static readonly LocaleText NewMessages = "Quick.Big.Home.Count.Messages".AsLocale("new messages");
    public static readonly LocaleText FriendRequest = "Quick.Big.Home.Count.Request".AsLocale("friend request");
    public static readonly LocaleText FriendRequests = "Quick.Big.Home.Count.Requests".AsLocale("friend requests");

    public static readonly LocaleText PartCounts = "Quick.Big.Home.Counts".AsLocale("What is new");
    public static readonly LocaleText FriendsOnline = "Quick.Big.Home.Friends".AsLocale("Friends online");
    public static readonly LocaleText SeeAll = "Quick.Big.Home.SeeAll".AsLocale("See all");
    public static readonly LocaleText Private = "Quick.Big.Home.Private".AsLocale("Private");
    public static readonly LocaleText NoFriendsYet = "Quick.Big.Home.NoFriends".AsLocale("No friends yet. Say hi to somebody, or find someone you know by name.");
    public static readonly LocaleText FindPeople = "Quick.Big.Home.FindPeople".AsLocale("Find someone");

    public static readonly LocaleText GoBackTo = "Quick.Big.Home.Places".AsLocale("Go back to");
    public static readonly LocaleText PlacesToGo = "Quick.Big.Home.PlacesToGo".AsLocale("Places to go");
    public static readonly LocaleText SeeAllWorlds = "Quick.Big.Home.SeeAllWorlds".AsLocale("See all worlds");
    public static readonly LocaleText WorldsOffline = "Quick.Big.Home.WorldsOffline".AsLocale("The world list can't be reached right now. Your own home always works.");
    public static readonly LocaleText NoPlaces = "Quick.Big.Home.NoPlaces".AsLocale("No worlds to show right now. You can always start your own.");

    public static readonly LocaleText Nothing = "Quick.Big.Home.Nothing".AsLocale("You put everything away. Press Edit to bring it back.");
    public static readonly LocaleText EditHint = "Quick.Big.Home.EditHint".AsLocale("Hold a part and drop it where you want it, or press it and then the place. Press × to put it away.");
    public static readonly LocaleText EditHintAway = "Quick.Big.Home.EditHintAway".AsLocale("Hold a part and drop it where you want it, or press it and then the place. Bring back what you put away:");
    public static readonly LocaleText StartedOver = "Quick.Big.Home.StartedOver".AsLocale("This is how the page looks for everybody at first.");
}
