// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Localization;

namespace Lumora.Core.Components.UI;

internal static class QuickWorldLocale
{
    public static readonly LocaleText Title = "Quick.Worlds.Title".AsLocale("Worlds");
    public static readonly LocaleText Search = "Quick.Worlds.Search".AsLocale("Search worlds, creators and tags");
    public static readonly LocaleText ClearSearch = "Quick.Worlds.ClearSearch".AsLocale("Clear the search");
    public static readonly LocaleText PasteSearch = "Quick.Worlds.PasteSearch".AsLocale("Paste from your clipboard");
    public static readonly LocaleText Refresh = "Quick.Worlds.Refresh".AsLocale("Look again");

    public static readonly LocaleText ShelfFriends = "Quick.Worlds.Shelf.Friends".AsLocale("Friends' sessions");
    public static readonly LocaleText ShelfNow = "Quick.Worlds.Shelf.Now".AsLocale("Happening now");
    public static readonly LocaleText ShelfPopular = "Quick.Worlds.Shelf.Popular".AsLocale("Popular");
    public static readonly LocaleText ShelfSaved = "Quick.Worlds.Shelf.Saved".AsLocale("Saved");
    public static readonly LocaleText ShelfRecent = "Quick.Worlds.Shelf.Recent".AsLocale("Recently visited");
    public static LocaleText Results(string text) => "Quick.Worlds.Results".AsLocale("Results for \"{0}\"", text);

    public static readonly LocaleText NowEmpty = "Quick.Worlds.Now.Empty".AsLocale("Nobody is in an open session right now.");
    public static readonly LocaleText SavedEmpty = "Quick.Worlds.Saved.Empty".AsLocale("Worlds you save show up here.");
    public static readonly LocaleText RecentEmpty = "Quick.Worlds.Recent.Empty".AsLocale("Worlds you visit show up here.");
    public static readonly LocaleText SignedOut = "Quick.Worlds.SignedOut".AsLocale("Sign in to save worlds and see where you have been.");
    public static readonly LocaleText Loading = "Quick.Worlds.Loading".AsLocale("Loading...");
    public static readonly LocaleText Searching = "Quick.Worlds.Searching".AsLocale("Searching...");
    public static readonly LocaleText Offline = "Quick.Worlds.Offline".AsLocale("The world list can't be reached right now.");
    public static LocaleText NoResults(string text) => "Quick.Worlds.NoResults".AsLocale("No worlds match \"{0}\".", text);

    public static LocaleText By(string name) => "Quick.Worlds.By".AsLocale("by {0}", name);
    public static LocaleText HostedBy(string name) => "Quick.Worlds.HostedBy".AsLocale("Hosted by {0}", name);
    public static LocaleText FriendHere(string name) => "Quick.Worlds.FriendHere".AsLocale("{0} is here", name);
    public static LocaleText TwoFriendsHere(string first, string second) => "Quick.Worlds.TwoFriendsHere".AsLocale("{0} and {1} are here", first, second);
    public static LocaleText FriendsHere(string first, int more) => "Quick.Worlds.FriendsHere".AsLocale("{0} and {1} more are here", first, more);
    public static readonly LocaleText VisitedToday = "Quick.Worlds.VisitedToday".AsLocale("Visited today");
    public static readonly LocaleText VisitedYesterday = "Quick.Worlds.VisitedYesterday".AsLocale("Visited yesterday");
    public static LocaleText VisitedDays(int days) => "Quick.Worlds.VisitedDays".AsLocale("Visited {0} days ago", days);
    public static readonly LocaleText Mature = "Quick.Worlds.Mature".AsLocale("18+");

    public static readonly LocaleText JoinAFriend = "Quick.World.JoinAFriend".AsLocale("Join a friend");
    public static LocaleText JoinFriend(string name) => "Quick.World.JoinFriend".AsLocale("Join {0}", name);
    public static LocaleText FriendWhere(string host, int people, int capacity)
        => "Quick.World.FriendWhere".AsLocale("In {0}'s session, {1} of {2} people", host, people, capacity);
    public static readonly LocaleText FullWait = "Quick.World.FullWait".AsLocale("Full right now, press to wait for a place");
    public static readonly LocaleText NoFriendsHere = "Quick.World.NoFriendsHere".AsLocale("None of your friends are in this world right now");
    public static readonly LocaleText JoinBusiest = "Quick.World.JoinBusiest".AsLocale("Join the busiest open session");
    public static LocaleText JoinSession(string host) => "Quick.World.JoinSession".AsLocale("Join {0}'s session", host);
    public static LocaleText BusiestWhere(int people, int capacity)
        => "Quick.World.BusiestWhere".AsLocale("Busiest open session, {0} of {1} people", people, capacity);
    public static readonly LocaleText NoOpenSession = "Quick.World.NoOpenSession".AsLocale("No open session with room right now");
    public static readonly LocaleText StartPrivate = "Quick.World.StartPrivate".AsLocale("Start my own private session");
    public static readonly LocaleText StartPrivateNote = "Quick.World.StartPrivate.Note".AsLocale("A new session only you can get into, invite people from there");
    public static readonly LocaleText NotPublished = "Quick.World.NotPublished".AsLocale("Only published worlds can be started from here");
    public static readonly LocaleText SignInFirst = "Quick.World.SignInFirst".AsLocale("Sign in first");
    public static LocaleText Starting(string world) => "Quick.World.Starting".AsLocale("Starting your private session of {0}...", world);
    public static LocaleText Started(string world) => "Quick.World.Started".AsLocale("Your private session of {0} is open.", world);
    public static LocaleText StartFailed(string reason) => "Quick.World.StartFailed".AsLocale("Couldn't start it: {0}", reason);
    public static LocaleText Joining(string host) => "Quick.World.Joining".AsLocale("Joining {0}'s session...", host);
    public static LocaleText JoinFailed(string reason) => "Quick.World.JoinFailed".AsLocale("Couldn't join: {0}", reason);
    public static LocaleText Busy(string world) => "Quick.World.Busy".AsLocale("Already joining {0}, wait for it or cancel it first", world);
    public static readonly LocaleText Cancel = "Quick.World.Cancel".AsLocale("Cancel");

    public static readonly LocaleText Save = "Quick.World.Save".AsLocale("Save");
    public static readonly LocaleText SaveNote = "Quick.World.Save.Note".AsLocale("Keep it with your saved worlds");
    public static readonly LocaleText Saved = "Quick.World.Saved".AsLocale("Saved");
    public static LocaleText SavedNote(string list) => "Quick.World.Saved.Note".AsLocale("In {0}, press to remove", list);
    public static readonly LocaleText SaveSignedOut = "Quick.World.Save.SignedOut".AsLocale("Sign in to save worlds");
    public static readonly LocaleText SaveNotPublished = "Quick.World.Save.NotPublished".AsLocale("Only published worlds can be saved");
    public static LocaleText SaveFailed(string reason) => "Quick.World.Save.Failed".AsLocale("Couldn't save it: {0}", reason);
    public static readonly LocaleText NoAnswer = "Quick.World.NoAnswer".AsLocale("the world list didn't answer");
    public static readonly LocaleText DefaultList = "Quick.World.DefaultList".AsLocale("Saved worlds");

    public static readonly LocaleText Nobody = "Quick.World.Nobody".AsLocale("Nobody here right now");
    public static readonly LocaleText OnePersonNow = "Quick.World.OnePersonNow".AsLocale("1 person here now");
    public static LocaleText PeopleNow(int people) => "Quick.World.PeopleNow".AsLocale("{0} people here now", people);
    public static LocaleText Visits(long visits) => "Quick.World.Visits".AsLocale("{0} visits", visits);
    public static readonly LocaleText NoDescription = "Quick.World.NoDescription".AsLocale("No description yet.");
}
