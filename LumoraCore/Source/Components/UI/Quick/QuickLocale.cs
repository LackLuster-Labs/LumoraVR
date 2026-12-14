// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Localization;

namespace Lumora.Core.Components.UI;

internal static class QuickLocale
{
    public static readonly LocaleText TitleHome = "Quick.Title.Home".AsLocale("Quick Menu");
    public static readonly LocaleText TitleSafety = "Quick.Title.Safety".AsLocale("Safety");
    public static readonly LocaleText TitleNameplates = "Quick.Title.Nameplates".AsLocale("Nameplates");

    public static readonly LocaleText Explore = "Quick.Section.Explore".AsLocale("Explore");
    public static readonly LocaleText Actions = "Quick.Section.Actions".AsLocale("Quick actions");

    public static readonly LocaleText Worlds = "Quick.Tile.Worlds".AsLocale("Worlds");
    public static readonly LocaleText Avatars = "Quick.Tile.Avatars".AsLocale("Avatars");
    public static readonly LocaleText Friends = "Quick.Tile.Friends".AsLocale("Friends");
    public static readonly LocaleText Inventory = "Quick.Tile.Inventory".AsLocale("Inventory");
    public static readonly LocaleText Home = "Quick.Tile.Home".AsLocale("Home");
    public static readonly LocaleText Respawn = "Quick.Tile.Respawn".AsLocale("Respawn");
    public static readonly LocaleText Safety = "Quick.Tile.Safety".AsLocale("Safety");
    public static readonly LocaleText Nameplates = "Quick.Tile.Nameplates".AsLocale("Nameplates");

    public static readonly LocaleText Microphone = "Quick.Mic".AsLocale("Microphone");
    public static readonly LocaleText MicOn = "Quick.Mic.On".AsLocale("On");
    public static readonly LocaleText MicMuted = "Quick.Mic.Muted".AsLocale("Muted");
    public static readonly LocaleText MicHold = "Quick.Mic.Hold".AsLocale("Push to talk");
    public static readonly LocaleText MicMore = "Quick.Mic.More".AsLocale("Voice range and push to talk");
    public static readonly LocaleText PushToTalk = "Quick.Mic.PushToTalk".AsLocale("Push to talk");
    public static readonly LocaleText PushToTalkHint = "Quick.Mic.PushToTalk.Hint".AsLocale("Only sends while you hold its button");
    public static readonly LocaleText Volume = "Quick.Volume".AsLocale("Volume");
    public static readonly LocaleText Seated = "Quick.Seated".AsLocale("Seated Mode");

    public static readonly LocaleText TabHome = "Quick.Tab.Home".AsLocale("Home");
    public static readonly LocaleText TabSocial = "Quick.Tab.Social".AsLocale("Social");
    public static readonly LocaleText TabHere = "Quick.Tab.Here".AsLocale("Here");
    public static readonly LocaleText TabCamera = "Quick.Tab.Camera".AsLocale("Camera");
    public static readonly LocaleText TabSettings = "Quick.Tab.Settings".AsLocale("Settings");

    public static readonly LocaleText ToAdvanced = "Quick.ToAdvanced".AsLocale("Switch to Advanced UI");
    public static readonly LocaleText ToSimple = "Quick.ToSimple".AsLocale("Switch to Simple UI");
    public static readonly LocaleText Exit = "Quick.Exit".AsLocale("Exit Lumora");
    public static readonly LocaleText Close = "Quick.Close".AsLocale("Close");
    public static readonly LocaleText Back = "Quick.Back".AsLocale("Back");
    public static readonly LocaleText SignIn = "Quick.SignIn".AsLocale("Sign in");
    public static readonly LocaleText SignInHint = "Quick.SignIn.Hint".AsLocale("Not signed in");
    public static readonly LocaleText NoWorld = "Quick.NoWorld".AsLocale("No world");
    public static readonly LocaleText PeopleTip = "Quick.PeopleTip".AsLocale("People in this world");
    public static LocaleText Online(int count) => "Quick.Online".AsLocale("{0} online", count);

    public static readonly LocaleText Groups = "Quick.Social.Groups".AsLocale("Groups");
    public static readonly LocaleText Messages = "Quick.Social.Messages".AsLocale("Messages");
    public static readonly LocaleText Requests = "Quick.Social.Requests".AsLocale("Requests");
    public static readonly LocaleText OnlineNow = "Quick.Social.OnlineNow".AsLocale("Online now");
    public static readonly LocaleText NobodyOnline = "Quick.Social.NobodyOnline".AsLocale("None of your friends are online right now.");
    public static readonly LocaleText SignedOut = "Quick.Social.SignedOut".AsLocale("Sign in to see your friends, groups and messages.");
    public static readonly LocaleText Join = "Quick.Social.Join".AsLocale("Join");
    public static readonly LocaleText Chat = "Quick.Social.Chat".AsLocale("Chat");
    public static LocaleText Unread(int count) => "Quick.Social.Unread".AsLocale("{0} new", count);
    public static LocaleText Waiting(int count) => "Quick.Social.Waiting".AsLocale("{0} waiting", count);

    public static readonly LocaleText Invite = "Quick.Here.Invite".AsLocale("Invite friends");
    public static readonly LocaleText PeopleHere = "Quick.Here.People".AsLocale("People here");
    public static readonly LocaleText ChatHere = "Quick.Here.Chat".AsLocale("Chat here");
    public static readonly LocaleText WorldInfo = "Quick.Here.Info".AsLocale("World info");
    public static readonly LocaleText Leave = "Quick.Here.Leave".AsLocale("Leave world");
    public static readonly LocaleText PasteNote = "Quick.Here.Paste.Note".AsLocale("Pictures, links or text from your clipboard, into this world");
    public static readonly LocaleText AtHome = "Quick.Here.AtHome".AsLocale("Your own space, only you are here unless you invite someone.");
    public static LocaleText HostedBy(string host) => "Quick.Here.HostedBy".AsLocale("Hosted by {0}", host);
    public static LocaleText Count(int count) => "Quick.Here.Count".AsLocale("{0} here", count);

    public static readonly LocaleText SafetyHint = "Quick.Safety.Hint".AsLocale("Muting and blocking only change what you hear and see. Someone you block is hidden from you everywhere.");
    public static readonly LocaleText SafetyEmpty = "Quick.Safety.Empty".AsLocale("Nobody else is here right now.");
    public static readonly LocaleText MuteForMe = "Quick.Safety.Mute".AsLocale("Mute");
    public static readonly LocaleText Unmute = "Quick.Safety.Unmute".AsLocale("Unmute");
    public static readonly LocaleText Block = "Quick.Safety.Block".AsLocale("Block");
    public static readonly LocaleText Unblock = "Quick.Safety.Unblock".AsLocale("Unblock");
    public static readonly LocaleText Report = "Quick.Safety.Report".AsLocale("Report");
    public static readonly LocaleText BlockedAccounts = "Quick.Safety.Blocked".AsLocale("Blocked accounts");
    public static readonly LocaleText Guest = "Quick.Safety.Guest".AsLocale("Guest, no account");

    public static readonly LocaleText ChatBubbles = "Quick.Nameplates.Bubbles".AsLocale("Chat bubbles");
    public static readonly LocaleText ChatBubblesHint = "Quick.Nameplates.Bubbles.Hint".AsLocale("A bubble beside someone's head while they type");

    public static readonly LocaleText CameraOpen = "Quick.Camera.Open".AsLocale("Take out the camera");
    public static readonly LocaleText CameraShow = "Quick.Camera.Show".AsLocale("Show the camera");
    public static readonly LocaleText CameraAway = "Quick.Camera.Away".AsLocale("Put the camera away");
    public static readonly LocaleText CameraHint = "Quick.Camera.Hint".AsLocale("A camera you can hold, place or let follow you. Photos go to your inventory.");
    public static readonly LocaleText Photos = "Quick.Camera.Photos".AsLocale("Your photos");
}
