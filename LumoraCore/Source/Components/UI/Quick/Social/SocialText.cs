// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Localization;

namespace Lumora.Core.Components.UI;

// words for the simple menus social pages, anything the big dash already has a word for uses that one
internal static class SocialText
{
    public static readonly LocaleText Where = "Quick.People.Where".AsLocale("Where friends are");
    public static readonly LocaleText All = "Quick.People.All".AsLocale("All friends");
    public static readonly LocaleText Blocked = "Quick.People.Blocked".AsLocale("Blocked");
    public static readonly LocaleText Mine = "Quick.People.Mine".AsLocale("My profile");
    public static readonly LocaleText Find = "Quick.People.Find".AsLocale("Find someone by name");
    public static LocaleText Found(string words) => "Quick.People.Found".AsLocale("People called {0}", words);

    public static readonly LocaleText NoFriends = "Quick.People.NoFriends".AsLocale(
        "No friends yet. Find someone by name, or add the people you meet under People here.");
    public static readonly LocaleText Unreachable = "Quick.People.Unreachable".AsLocale(
        "Your friends list can't be reached right now. It comes back by itself once you are online again.");

    public static LocaleText PeopleOf(int people, int room) => "Quick.People.Place.Count".AsLocale("{0} of {1} people", people, room);
    public static LocaleText Pair(string first, string second) => "Quick.People.Place.Pair".AsLocale("{0}, {1}", first, second);
    public static readonly LocaleText OpenToAll = "Quick.People.Place.Open".AsLocale("open to everyone");
    public static readonly LocaleText FriendsOnly = "Quick.People.Place.Friends".AsLocale("friends only");
    public static readonly LocaleText InvitedOnly = "Quick.People.Place.Invited".AsLocale("only people who are asked in");
    public static readonly LocaleText NetworkOnly = "Quick.People.Place.Network".AsLocale("only people on the same network");
    public static readonly LocaleText Shut = "Quick.People.Place.Shut".AsLocale("Only people who are asked in");
    public static readonly LocaleText Hidden = "Quick.People.Place.Hidden".AsLocale("In a private world");
    public static readonly LocaleText HiddenLine = "Quick.People.Place.Hidden.Line".AsLocale("Where that is stays with them");
    public static readonly LocaleText Nowhere = "Quick.People.Place.Nowhere".AsLocale("Not in a world right now");
    public static readonly LocaleText NowhereLine = "Quick.People.Place.Nowhere.Line".AsLocale("A good moment to ask them over");
    public static readonly LocaleText JoinThem = "Quick.People.JoinThem".AsLocale("Join them");
    public static readonly LocaleText WaitPlace = "Quick.People.WaitPlace".AsLocale("Wait for a place");
    public static readonly LocaleText WaitingPlace = "Quick.People.WaitingPlace".AsLocale("Waiting");
    public static readonly LocaleText Full = "Quick.People.Full".AsLocale("Full");
    public static readonly LocaleText WithYou = "Quick.People.WithYou".AsLocale("With you");
    public static readonly LocaleText GoThere = "Quick.People.GoThere".AsLocale("Go there");

    public static LocaleText Online(int count) => "Quick.People.Online".AsLocale("Online, {0}", count);
    public static LocaleText Offline(int count) => "Quick.People.Offline".AsLocale("Offline, {0}", count);
    public static LocaleText LastSeen(string when) => "Quick.People.LastSeen".AsLocale("Last seen {0}", when);
    public static LocaleText WantIn(int count) => "Quick.People.WantIn".AsLocale("They want to join you, {0}", count);
    public static LocaleText WantFriends(int count) => "Quick.People.WantFriends".AsLocale("They want to be friends, {0}", count);
    public static LocaleText YouAsked(int count) => "Quick.People.YouAsked".AsLocale("You asked them, {0}", count);
    public static readonly LocaleText NoRequests = "Quick.People.NoRequests".AsLocale(
        "Nobody is waiting for an answer. Friend requests and people who want to join you show up here.");
    public static LocaleText HereIn(int count, string world) => "Quick.People.HereIn".AsLocale("{0} in {1}", count, world);
    public static readonly LocaleText Alone = "Quick.People.Alone".AsLocale("Nobody else is here right now.");
    public static readonly LocaleText HostTools = "Quick.People.HostTools".AsLocale("Host tools");
    public static readonly LocaleText HostToolsLine = "Quick.People.HostTools.Line".AsLocale("Roles, kick and ban for the world you host");
    public static readonly LocaleText SeeAll = "Quick.People.SeeAll".AsLocale("See all");

    public static LocaleText WhereNow(string name) => "Quick.People.WhereNow".AsLocale("Where {0} is now", name);
    public static LocaleText AlsoOne(string name) => "Quick.People.Also.One".AsLocale("{0} is there too", name);
    public static LocaleText AlsoMany(string name, int more) => "Quick.People.Also.Many".AsLocale("{0} and {1, plural, one {# more friend} other {# more friends}} are there too", name, more);
    public static readonly LocaleText Note = "Quick.People.Note".AsLocale("Your note, only you see it");
    public static readonly LocaleText NoteHint = "Quick.People.Note.Hint".AsLocale("Write something to remember");
    public static readonly LocaleText Write = "Quick.People.Write".AsLocale("Send a message");
    public static readonly LocaleText Invite = "Quick.People.Invite".AsLocale("Invite to my world");
    public static readonly LocaleText PinOn = "Quick.People.Pin".AsLocale("Put on my Quick Menu");
    public static readonly LocaleText PinOff = "Quick.People.Unpin".AsLocale("Take off my Quick Menu");
    public static readonly LocaleText More = "Quick.People.More".AsLocale("More");
    public static readonly LocaleText Less = "Quick.People.Less".AsLocale("Less");
    public static readonly LocaleText KeepTop = "Quick.People.KeepTop".AsLocale("Keep at the top of my friends");
    public static readonly LocaleText LetGo = "Quick.People.LetGo".AsLocale("Don't keep at the top");
    public static readonly LocaleText SayYes = "Quick.People.SayYes".AsLocale("Yes, be friends");
    public static readonly LocaleText SayNo = "Quick.People.SayNo".AsLocale("No, thanks");
    public static readonly LocaleText Report = "Quick.People.Report".AsLocale("Report");
    public static readonly LocaleText NotFriends = "Quick.People.NotFriends".AsLocale("You see where someone is once you are friends.");

    public static readonly LocaleText NoChats = "Quick.People.NoChats".AsLocale(
        "No messages yet. Press Chat next to a friend to write the first one.");
    public static readonly LocaleText PickChat = "Quick.People.PickChat".AsLocale("Pick a chat on the left to read it.");
    public static LocaleText YouSaid(string words) => "Quick.People.YouSaid".AsLocale("You: {0}", words);
    public static LocaleText SentThing(string name) => "Quick.People.SentThing".AsLocale("Sent {0}", name);
    public static LocaleText InviteTo(string world) => "Quick.People.InviteTo".AsLocale("Invite to {0}", world);

    public static readonly LocaleText QuietLine = "Quick.Alerts.Quiet.Line".AsLocale(
        "Nothing new. Friend requests, people who want to join you, invites and messages show up here.");
    public static readonly LocaleText SignedOut = "Quick.Alerts.SignedOut".AsLocale("Sign in to get friend requests, invites and messages.");
    public static readonly LocaleText WantsFriends = "Quick.Alerts.WantsFriends".AsLocale("Wants to be friends");
    public static LocaleText InvitesYou(string world) => "Quick.Alerts.InvitesYou".AsLocale("Invites you to {0}", world);
    public static LocaleText NewMessages(int count, string last) => "Quick.Alerts.NewMessages".AsLocale("{0} new: {1}", count, last);
    public static readonly LocaleText Answer = "Quick.Alerts.Answer".AsLocale("Answer");
    public static readonly LocaleText Seen = "Quick.Alerts.Seen".AsLocale("Seen");
}
