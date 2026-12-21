// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Helio.UI;
using Helio.UI.Layout;
using Helio.UI.Listing;
using Lumora.Core.Assets;
using Lumora.Core.Localization;
using Lumora.Core.Math;
using Lumora.Core.Networking.Session;

namespace Lumora.Core.Components.UI;

public static class SessionLocale
{
    public static readonly LocaleText TabSettings = "Session.Tab.Settings".AsLocale("Settings");
    public static readonly LocaleText TabUsers = "Session.Tab.Users".AsLocale("Users");
    public static readonly LocaleText TabChat = "Session.Tab.Chat".AsLocale("Chat");
    public static readonly LocaleText TabPermissions = "Session.Tab.Permissions".AsLocale("Permissions");

    public static readonly LocaleText ChatLine = "Session.Chat.Line".AsLocale("Everyone in this session sees what you write.");
    public static readonly LocaleText SavingLine = "Session.Saving.Line".AsLocale("Keep what this world is now, for yourself or for everybody.");
    public static LocaleText PeopleOf(int here, int most) => "Session.Users.Of".AsLocale("{0} of {1} people", here, most);

    // HeadOpen is for a host whose name never came
    public static LocaleText HeadHosting(string access, int here, int most) => "Session.Head.Hosting".AsLocale("{0}, {1} of {2} people, you are the host", access, here, most);
    public static LocaleText HeadHosted(string access, int here, int most, string host) => "Session.Head.Hosted".AsLocale("{0}, {1} of {2} people, hosted by {3}", access, here, most, host);
    public static LocaleText HeadOpen(string access, int here, int most) => "Session.Head.Open".AsLocale("{0}, {1} of {2} people", access, here, most);

    public static readonly LocaleText GroupEars = "Session.Users.Group.Ears".AsLocale("How loud for you");
    public static readonly LocaleText GroupBuilding = "Session.Users.Group.Building".AsLocale("Editing each other");
    public static readonly LocaleText GroupOrder = "Session.Users.Group.Order".AsLocale("Keeping order");
    public static readonly LocaleText EditsYou = "Session.Users.EditsYou".AsLocale("can edit you");

    public static readonly LocaleText Later = "Session.Settings.Later".AsLocale("Idle people and clean-up");
    public static readonly LocaleText SaveChangesHint = "Session.Settings.SaveChanges.Hint".AsLocale("Over the copy in your inventory, or as a new one when there is none yet");
    public static readonly LocaleText SaveHomeHint = "Session.Settings.SaveChanges.Home".AsLocale("Your home looks like this the next time you start");
    public static readonly LocaleText SaveCopyHint = "Session.Settings.SaveCopy.Hint".AsLocale("A new one in your inventory, the old one stays as it is");
    public static readonly LocaleText PublishHint = "Session.Settings.Publish.Hint".AsLocale("Others can find and open it. You look over what they will read first");

    public static readonly LocaleText ChatEmpty =
        "Session.Chat.Empty".AsLocale("Nothing said here yet.");

    public static LocaleText ChatTypingOne(string name) => "Session.Chat.Typing.One".AsLocale("{0} is typing…", name);

    public static LocaleText ChatTypingTwo(string first, string second)
        => "Session.Chat.Typing.Two".AsLocale("{0} and {1} are typing…", first, second);

    public static LocaleText ChatTypingMany(int count) => "Session.Chat.Typing.Many".AsLocale("{0} people are typing…", count);

    public static readonly LocaleText NoWorld = "Session.NoWorld".AsLocale("No world open.");
    public static readonly LocaleText Syncing = "Session.Syncing".AsLocale("Still receiving the host's settings.");
    public static readonly LocaleText IntroGuest =
        "Session.Settings.Intro.Guest".AsLocale("Only the host changes these. You are seeing the host's settings.");

    public static readonly LocaleText SectionWorld = "Session.Settings.World".AsLocale("World");
    public static readonly LocaleText SectionAccess = "Session.Settings.Access".AsLocale("Access");
    public static readonly LocaleText SectionSession = "Session.Settings.Session".AsLocale("Session");
    public static readonly LocaleText SectionSaving = "Session.Settings.Saving".AsLocale("Saving");

    public static readonly LocaleText Name = "Session.Settings.Name".AsLocale("Name");
    public static readonly LocaleText NameHint =
        "Session.Settings.Name.Hint".AsLocale("What the session is listed as and what everyone in it sees");
    public static readonly LocaleText NamePlaceholder = "Session.Settings.Name.Placeholder".AsLocale("Session name");
    public static readonly LocaleText Description = "Session.Settings.Description".AsLocale("Description");
    public static readonly LocaleText NoDescription = "Session.Settings.Description.None".AsLocale("None");
    public static readonly LocaleText DescriptionHint =
        "Session.Settings.Description.Hint".AsLocale("Shown on the session lists and to people before they join");
    public static readonly LocaleText DescriptionPlaceholder =
        "Worlds.Sheet.Description.Hint".AsLocale("A line people read before joining (optional)");
    public static readonly LocaleText SectionListing = "Session.Settings.Listing".AsLocale("Listing");
    public static readonly LocaleText Tags = "Session.Settings.Tags".AsLocale("World tags");
    public static readonly LocaleText TagsHint = "Session.Settings.Tags.Hint".AsLocale("Separate tags with commas. Up to 16 tags, 32 characters each");
    public static readonly LocaleText TagsInvalid = "Session.Settings.Tags.Invalid".AsLocale("Tags unchanged. Use up to 16 short tags with letters, numbers, spaces or - _ + .");
    public static readonly LocaleText LoadingGroups = "Session.Settings.HostFor.Loading".AsLocale("Loading groups…");
    public static readonly LocaleText NoGroups = "Session.Settings.HostFor.Empty".AsLocale("No groups available. You need permission to host for a group.");
    public static readonly LocaleText RefreshGroups = "Session.Settings.HostFor.Refresh".AsLocale("Refresh");
    public static readonly LocaleText HostForHint = "Session.Settings.HostFor.Hint".AsLocale(
        "A group's session shows the group's tag, Who can join then picks between its members and anyone");
    public static readonly LocaleText Language = "Session.Settings.Language".AsLocale("Language spoken");
    public static readonly LocaleText LanguageHint =
        "Session.Settings.Language.Hint".AsLocale("People can look for sessions in their own language");
    public static readonly LocaleText Category = "Session.Settings.Category".AsLocale("What it's for");
    public static readonly LocaleText CategoryHint = "Session.Settings.Category.Hint".AsLocale("The session lists group sessions by it");
    public static readonly LocaleText Moods = "Session.Settings.Moods".AsLocale("Mood");
    public static readonly LocaleText MoodsHint = "Session.Settings.Moods.Hint".AsLocale("Up to 3, picking a fourth drops the oldest");
    public static readonly LocaleText NotSet = "Worlds.Sheet.NotSaid".AsLocale("Not set");
    public static readonly LocaleText MaxUsers = "Session.Settings.MaxUsers".AsLocale("Max users");
    public static readonly LocaleText AllowJoining = "Session.Settings.AllowJoining".AsLocale("Allow joining");
    public static readonly LocaleText AllowJoiningHint =
        "Session.Settings.AllowJoining.Hint".AsLocale("Off turns away anyone new, whatever the access level");
    public static readonly LocaleText WhoCanJoin = "Session.Settings.WhoCanJoin".AsLocale("Who can join");
    public static readonly LocaleText LocalStaysPrivate =
        "Session.Settings.WhoCanJoin.Local".AsLocale("Local is yours alone. Nobody else can join it");
    public static readonly LocaleText HideFromLists = "Session.Settings.HideFromLists".AsLocale("Hide from session lists");
    public static readonly LocaleText HideFromListsHint = "Session.Settings.HideFromLists.Hint".AsLocale(
        "Off every list and the local network. Invites, orbs and portals still work");
    public static readonly LocaleText Mature = "Session.Settings.Mature".AsLocale("18+");
    public static readonly LocaleText MatureHint = "Session.Settings.Mature.Hint".AsLocale(
        "Off the lists for anyone without a verified age, and only accounts with one can join. Turning it on sends out anyone here without one");
    public static readonly LocaleText MatureForced = "Session.Settings.Mature.Forced".AsLocale(
        "Its published world is mature, so the session stays 18+.");
    public static readonly LocaleText TickRate = "Session.Settings.TickRate".AsLocale("Tick rate");
    public static readonly LocaleText TickRateHint =
        "Session.Settings.TickRate.Hint".AsLocale("How often the session syncs. Everyone runs at this rate");
    public static readonly LocaleText StrictWrites = "Session.Settings.StrictWrites".AsLocale("Strict world lock");
    public static readonly LocaleText StrictWritesHint =
        "Session.Settings.StrictWrites.Hint".AsLocale("Guests only change what the world lets people use, like its buttons, players and props. Turn it off if something stops working for them");
    public static readonly LocaleText MobileFriendly = "Session.Settings.MobileFriendly".AsLocale("Mobile friendly");
    public static readonly LocaleText KickIdle = "Session.Settings.KickIdle".AsLocale("Kick idle people");
    public static readonly LocaleText IdleLimit = "Session.Settings.IdleLimit".AsLocale("Idle limit");
    public static readonly LocaleText CleanupAssets = "Session.Settings.CleanupAssets".AsLocale("Clean up unused assets");
    public static readonly LocaleText CleanupEvery = "Session.Settings.CleanupEvery".AsLocale("Clean up every");
    public static readonly LocaleText Autosave = "Session.Settings.Autosave".AsLocale("Autosave");
    public static readonly LocaleText NotActive =
        "Session.Settings.NotActive".AsLocale("Saved with the world, not active yet.");

    public static readonly LocaleText SaveChanges = "Session.Settings.SaveChanges".AsLocale("Save changes");
    public static readonly LocaleText SaveChangesButton = "Session.Settings.SaveChanges.Button".AsLocale("Save");
    public static readonly LocaleText SaveCopy = "Session.Settings.SaveCopy".AsLocale("Save a copy");
    public static readonly LocaleText SaveCopyButton = "Session.Settings.SaveCopy.Button".AsLocale("Save copy");
    public static readonly LocaleText HostOnly = "Session.Settings.HostOnly".AsLocale("Host only");
    public static readonly LocaleText CoHostOnly = "Session.Settings.CoHostOnly".AsLocale("Host and co-hosts only");
    public static readonly LocaleText Saved = "Session.Settings.Saved".AsLocale("Saved");
    public static readonly LocaleText SaveFailed = "Session.Settings.SaveFailed".AsLocale("Save failed");
    public static readonly LocaleText Publish = "Session.Settings.Publish".AsLocale("Publish this world");
    public static readonly LocaleText PublishButton = "Session.Settings.Publish.Button".AsLocale("Publish");
    public static readonly LocaleText WorldUrl = "Session.Settings.WorldUrl".AsLocale("Host on a server");
    public static LocaleText WorldUrlHint(string url) => "Session.Settings.WorldUrl.Hint".AsLocale("Put it in a server's config.json as a world: {0}", url);
    public static readonly LocaleText Uploading = "Session.Settings.Uploading".AsLocale("Uploading…");
    public static readonly LocaleText SignInFirst = "Session.Settings.SignInFirst".AsLocale("Sign in first");
    public static readonly LocaleText On = "Session.Settings.On".AsLocale("On");
    public static readonly LocaleText Off = "Session.Settings.Off".AsLocale("Off");

    public static readonly LocaleText People = "Session.Users.People".AsLocale("People here");
    public static readonly LocaleText AloneHost =
        "Session.Users.AloneHost".AsLocale("Just you so far. Moderation shows up next to people as they join.");
    public static readonly LocaleText AloneGuest = "Session.Users.AloneGuest".AsLocale("Just you so far.");
    public static readonly LocaleText You = "Session.Users.You".AsLocale("you");
    public static readonly LocaleText Mute = "Session.Users.Mute".AsLocale("Mute");
    public static readonly LocaleText Muted = "Session.Users.Muted".AsLocale("Muted");
    public static readonly LocaleText Silence = "Session.Users.Silence".AsLocale("Silence");
    public static readonly LocaleText Silenced = "Session.Users.Silenced".AsLocale("Silenced");
    public static readonly LocaleText Respawn = "Session.Users.Respawn".AsLocale("Respawn");
    public static readonly LocaleText Ban = "Session.Users.Ban".AsLocale("Ban");
    public static readonly LocaleText BanTitle = "Session.Users.Ban.Title".AsLocale("Ban this user?");
    public static readonly LocaleText MuteForMe = "Session.Users.MuteForMe".AsLocale("Mute for me");
    public static readonly LocaleText MutedForMe = "Session.Users.MutedForMe".AsLocale("Muted for me");
    public static readonly LocaleText BlockedByYou = "Session.Users.BlockedByYou".AsLocale("Blocked, hidden from you");

    public static LocaleText BanMessage(string userName, string worldName)
        => "Session.Users.Ban.Message".AsLocale(
            "\"{0}\" is disconnected and cannot come back to \"{1}\".", userName, worldName);

    public static LocaleText Minutes(int value) => "Session.Minutes".AsLocale("{0} min", value);

    public static LocaleText Seconds(int value) => "Session.Seconds".AsLocale("{0} s", value);

    public static LocaleText Hertz(int value) => "Session.Hertz".AsLocale("{0} Hz", value);

    public static string Percent(float value) => $"{value * 100f:0}%";
}
