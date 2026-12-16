// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Localization;

namespace Lumora.Core.Components.UI;

internal static class QuickWorldLocale
{
    public static readonly LocaleText Title = "Quick.Worlds.Title".AsLocale("Worlds");
    public static readonly LocaleText Search = "Quick.Worlds.Search".AsLocale("Search worlds");
    public static readonly LocaleText ClearSearch = "Quick.Worlds.ClearSearch".AsLocale("Clear the search");
    public static readonly LocaleText PasteSearch = "Quick.Worlds.PasteSearch".AsLocale("Paste from your clipboard");
    public static readonly LocaleText Again = "Quick.Worlds.Refresh".AsLocale("Look again");

    public static readonly LocaleText ListOpen = "Quick.Worlds.List.Open".AsLocale("Open now");
    public static readonly LocaleText ListOpenLine = "Quick.Worlds.List.Open.Line".AsLocale("Worlds with people in them you can walk into");
    public static readonly LocaleText ListOpenLocal = "Quick.Worlds.List.Open.Local".AsLocale("The world list can't be reached, these are on your own network");
    public static readonly LocaleText ListPopular = "Quick.Worlds.List.Popular".AsLocale("Popular");
    public static readonly LocaleText ListPopularLine = "Quick.Worlds.List.Popular.Line".AsLocale("Worlds people go to a lot these days");
    public static readonly LocaleText ListNew = "Quick.Worlds.List.New".AsLocale("New");
    public static readonly LocaleText ListNewLine = "Quick.Worlds.List.New.Line".AsLocale("The latest worlds people published");
    public static readonly LocaleText ListSaved = "Quick.Worlds.List.Saved".AsLocale("Saved");
    public static readonly LocaleText ListSavedLine = "Quick.Worlds.List.Saved.Line".AsLocale("Worlds you kept for later");
    public static readonly LocaleText ListBeen = "Quick.Worlds.List.Been".AsLocale("Been there");
    public static readonly LocaleText ListBeenLine = "Quick.Worlds.List.Been.Line".AsLocale("Worlds you were in, the last one first");
    public static readonly LocaleText ListMine = "Quick.Worlds.List.Mine".AsLocale("My worlds");
    public static readonly LocaleText ListMineLine = "Quick.Worlds.List.Mine.Line".AsLocale("Worlds you published and worlds you only saved");
    public static LocaleText Results(string text) => "Quick.Worlds.Results".AsLocale("Results for \"{0}\"", text);
    public static readonly LocaleText ResultsLine = "Quick.Worlds.Results.Line".AsLocale("Looked through the names, creators and tags of every world");
    public static readonly LocaleText ResultsLineLocal = "Quick.Worlds.Results.Local".AsLocale("Only looked through what is open now, the world list can't be reached");

    public static readonly LocaleText OpenEmpty = "Quick.Worlds.Open.Empty".AsLocale("Nobody has a world open right now. Start one and be the first.");
    public static readonly LocaleText PublishedEmpty = "Quick.Worlds.Published.Empty".AsLocale("Nobody has published a world yet.");
    public static readonly LocaleText SavedEmpty = "Quick.Worlds.Saved.Empty".AsLocale("Worlds you save show up here.");
    public static readonly LocaleText BeenEmpty = "Quick.Worlds.Recent.Empty".AsLocale("Worlds you visit show up here.");
    public static readonly LocaleText MineEmpty = "Quick.Worlds.Mine.Empty".AsLocale("Worlds you save or publish show up here.");
    public static readonly LocaleText SavedSignedOut = "Quick.Worlds.Saved.SignedOut".AsLocale("Sign in to save worlds and find them here.");
    public static readonly LocaleText BeenSignedOut = "Quick.Worlds.Been.SignedOut".AsLocale("Sign in and the worlds you visit show up here.");
    public static readonly LocaleText MineSignedOut = "Quick.Worlds.Mine.SignedOut".AsLocale("Sign in to see the worlds you made.");
    public static readonly LocaleText Loading = "Quick.Worlds.Loading".AsLocale("Loading...");
    public static readonly LocaleText Searching = "Quick.Worlds.Searching".AsLocale("Searching...");
    public static readonly LocaleText Offline = "Quick.Worlds.Offline".AsLocale("The world list can't be reached right now.");
    public static LocaleText NoResults(string text) => "Quick.Worlds.NoResults".AsLocale("No worlds match \"{0}\".", text);

    public static LocaleText By(string name) => "Quick.Worlds.By".AsLocale("by {0}", name);
    public static LocaleText HostedBy(string name) => "Quick.Worlds.HostedBy".AsLocale("Hosted by {0}", name);
    public static readonly LocaleText Published = "Quick.Worlds.Published".AsLocale("Published");
    public static LocaleText PublishedFor(string group) => "Quick.Worlds.PublishedFor".AsLocale("Published by {0}", group);
    public static readonly LocaleText OnlySaved = "Quick.Worlds.OnlySaved".AsLocale("Saved, only you have it");
    public static readonly LocaleText VisitedToday = "Quick.Worlds.VisitedToday".AsLocale("You were here today");
    public static readonly LocaleText VisitedYesterday = "Quick.Worlds.VisitedYesterday".AsLocale("Yesterday");
    public static LocaleText VisitedDays(int days) => "Quick.Worlds.VisitedDays".AsLocale("{0} days ago", days);
    public static readonly LocaleText VisitedLastWeek = "Quick.Worlds.VisitedLastWeek".AsLocale("Last week");
    public static LocaleText VisitedWeeks(int weeks) => "Quick.Worlds.VisitedWeeks".AsLocale("{0} weeks ago", weeks);
    public static LocaleText VisitedMonths(int months) => "Quick.Worlds.VisitedMonths".AsLocale("{0} months ago", months);
    public static readonly LocaleText Mature = "Quick.Worlds.Mature".AsLocale("18+");

    public static readonly LocaleText GoThere = "Quick.World.Go".AsLocale("Go there");
    public static readonly LocaleText OpenIt = "Quick.World.Open".AsLocale("Open it");
    public static LocaleText InsideWith(string host, int people, int capacity)
        => "Quick.World.InsideWith".AsLocale("{0} has it open, {1} of {2} people are in", host, people, capacity);
    public static readonly LocaleText FullWait = "Quick.World.FullWait".AsLocale("It is full. Press to wait for a place");
    public static readonly LocaleText HereAlready = "Quick.World.HereAlready".AsLocale("You are in it right now");
    public static readonly LocaleText OpenBehind = "Quick.World.OpenBehind".AsLocale("You still have it open. Press to go back in");
    public static readonly LocaleText NobodyYet = "Quick.World.NobodyYet".AsLocale("Nobody is there yet, you open it");
    public static readonly LocaleText AsSaved = "Quick.World.AsSaved".AsLocale("It opens the way you saved it");
    public static readonly LocaleText NobodySignIn = "Quick.World.NobodySignIn".AsLocale("Nobody is there. Sign in to open it yourself");
    public static readonly LocaleText Closed = "Quick.World.Closed".AsLocale("It is closed. You can go in again when someone has it open");
    public static readonly LocaleText NotPublished = "Quick.World.NotPublished".AsLocale("This world is not published, you can only visit while someone has it open.");
    public static LocaleText Starting(string world) => "Quick.World.Starting".AsLocale("Opening {0}...", world);
    public static LocaleText StartFailed(string reason) => "Quick.World.StartFailed".AsLocale("Couldn't open it: {0}", reason);
    public static LocaleText Joining(string host) => "Quick.World.Joining".AsLocale("On the way to {0}", host);
    public static LocaleText WaitingAt(string host) => "Quick.World.WaitingAt".AsLocale("Waiting for a place at {0}", host);
    public static LocaleText JoinFailed(string what, string hint) => "Quick.World.JoinFailed".AsLocale("{0}. {1}", what, hint);
    public static LocaleText Busy(string world) => "Quick.World.Busy".AsLocale("Already joining {0}, wait for it or cancel it first", world);
    public static readonly LocaleText Cancel = "Quick.World.Cancel".AsLocale("Cancel");

    public static readonly LocaleText AlsoOpen = "Quick.World.AlsoOpen".AsLocale("Other places it is open");
    public static LocaleText PeopleOf(int people, int capacity) => "Quick.World.PeopleOf".AsLocale("{0} of {1} people", people, capacity);
    public static readonly LocaleText Go = "Quick.World.GoShort".AsLocale("Go");
    public static readonly LocaleText Wait = "Quick.World.WaitShort".AsLocale("Wait");
    public static readonly LocaleText Here = "Quick.World.HereShort".AsLocale("Here");

    public static readonly LocaleText OwnTitle = "Quick.World.Own".AsLocale("Or start your own");
    public static readonly LocaleText StartMine = "Quick.World.StartMine".AsLocale("Start my own");
    public static readonly LocaleText WhoComesIn = "Quick.World.Who".AsLocale("Who can come in");
    public static readonly LocaleText WhoInvited = "Quick.World.Who.Invited".AsLocale("People I invite");
    public static readonly LocaleText WhoFriends = "Quick.World.Who.Friends".AsLocale("My friends");
    public static readonly LocaleText WhoAnyone = "Quick.World.Who.Anyone".AsLocale("Anyone");
    public static readonly LocaleText WhoInvitedHint = "Quick.World.Who.Invited.Hint".AsLocale("Only people you invite can come in.");
    public static readonly LocaleText WhoFriendsHint = "Quick.World.Who.Friends.Hint".AsLocale("Your friends can come in.");
    public static readonly LocaleText WhoAnyoneHint = "Quick.World.Who.Anyone.Hint".AsLocale("Everyone can find it and come in.");

    public static readonly LocaleText Save = "Quick.World.Save".AsLocale("Save");
    public static readonly LocaleText SaveTip = "Quick.World.Save.Note".AsLocale("Keep it with your saved worlds");
    public static readonly LocaleText Saved = "Quick.World.Saved".AsLocale("Saved");
    public static readonly LocaleText SavedTip = "Quick.World.Saved.Tip".AsLocale("Press to take it out of your saved worlds");
    public static readonly LocaleText SaveSignedOut = "Quick.World.Save.SignedOut".AsLocale("Sign in to save worlds");
    public static LocaleText SaveFailed(string reason) => "Quick.World.Save.Failed".AsLocale("Couldn't save it: {0}", reason);
    public static readonly LocaleText NoAnswer = "Quick.World.NoAnswer".AsLocale("the world list didn't answer");
    public static readonly LocaleText DefaultList = "Quick.World.DefaultList".AsLocale("Saved worlds");
    public static readonly LocaleText PinOn = "Quick.World.PinOn".AsLocale("Put on my Quick Menu");
    public static readonly LocaleText PinOff = "Quick.World.PinOff".AsLocale("Take off my Quick Menu");
    public static readonly LocaleText More = "Quick.World.More".AsLocale("More");

    public static readonly LocaleText Nobody = "Quick.World.Nobody".AsLocale("Nobody here right now");
    public static readonly LocaleText OnePersonNow = "Quick.World.OnePersonNow".AsLocale("1 person here now");
    public static LocaleText PeopleNow(int people) => "Quick.World.PeopleNow".AsLocale("{0} people here now", people);
    public static readonly LocaleText NoDescription = "Quick.World.NoDescription".AsLocale("No description yet.");
    public static readonly LocaleText YourSave = "Quick.World.YourSave".AsLocale("Your own world");

    public static readonly LocaleText FactsTitle = "Quick.World.Facts".AsLocale("About this world");
    public static readonly LocaleText FactVisits = "Quick.World.Fact.Visits".AsLocale("Visits");
    public static readonly LocaleText FactLikes = "Quick.World.Fact.Likes".AsLocale("Likes");
    public static readonly LocaleText FactPublished = "Quick.World.Fact.Published".AsLocale("Published");
    public static readonly LocaleText FactChanged = "Quick.World.Fact.Changed".AsLocale("Last changed");
    public static readonly LocaleText FactDevice = "Quick.World.Fact.Device".AsLocale("Device");
    public static readonly LocaleText FactTags = "Quick.World.Fact.Tags".AsLocale("Tags, press one to see more like it");

    public static readonly LocaleText StartTitle = "Quick.Worlds.Start".AsLocale("Start a world");
    public static readonly LocaleText StartLine = "Quick.Worlds.Start.Line".AsLocale("Pick one, say who can come in, and go");
    public static LocaleText StartGo(string world) => "Quick.Worlds.Start.Go".AsLocale("Open {0}", world);
    public static readonly LocaleText StartHome = "Quick.Worlds.Start.Home".AsLocale("A calm place at dusk");
    public static readonly LocaleText StartGrid = "Quick.Worlds.Start.Grid".AsLocale("A wide empty floor at sunset");
    public static readonly LocaleText StartScratch = "Quick.Worlds.Start.Scratch".AsLocale("Full of things to try out");
    public static readonly LocaleText StartShaders = "Quick.Worlds.Start.Shaders".AsLocale("Materials and effects to see");
}
