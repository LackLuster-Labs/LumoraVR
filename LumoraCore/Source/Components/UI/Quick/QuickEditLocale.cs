// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Localization;

namespace Lumora.Core.Components.UI;

internal static class QuickEditLocale
{
    public static readonly LocaleText GoTo = "Quick.Section.GoTo".AsLocale("Go to");
    public static readonly LocaleText Do = "Quick.Section.Actions".AsLocale("Quick actions");

    public static readonly LocaleText Title = "Quick.Edit.Title".AsLocale("Make it yours");
    public static readonly LocaleText Hint = "Quick.Edit.Hint".AsLocale(
        "Hold a button and drop it where you want it, or press it and then the place. Press × to take it off. Add brings up everything you can put here, your own worlds, avatars and friends too.");
    public static LocaleText PickedHint(string name) => "Quick.Edit.Picked".AsLocale("Now press the place where {0} should go. Press it again to leave it where it is.", name);
    public static readonly LocaleText PutLast = "Quick.Edit.PutLast".AsLocale("Put it here");
    public static readonly LocaleText DropHere = "Quick.Edit.DropHere".AsLocale("Nothing here, drop a button here if you like");
    public static readonly LocaleText StartedOver = "Quick.Edit.StartedOver".AsLocale("This is the menu everybody starts with.");
    public static readonly LocaleText BringBack = "Quick.Edit.BringBack".AsLocale("Bring mine back");
    public static readonly LocaleText Empty = "Quick.Edit.Empty".AsLocale("You took everything off. Press Edit to put buttons back.");
    public static LocaleText TakeOff(string name) => "Quick.Edit.TakeOff".AsLocale("Take {0} off", name);

    public static readonly LocaleText Add = "Quick.Edit.Add".AsLocale("Add");
    public static readonly LocaleText AddTitle = "Quick.Add.Title".AsLocale("Add a button");
    public static readonly LocaleText AddDo = "Quick.Add.Do".AsLocale("Do");
    public static readonly LocaleText AddYours = "Quick.Add.Yours".AsLocale("Yours");
    public static readonly LocaleText AWorld = "Quick.Add.World".AsLocale("A world…");
    public static readonly LocaleText AnAvatar = "Quick.Add.Avatar".AsLocale("An avatar…");
    public static readonly LocaleText AFriend = "Quick.Add.Friend".AsLocale("A friend…");
    public static readonly LocaleText PickWorld = "Quick.Add.PickWorld".AsLocale("Pick a world");
    public static readonly LocaleText PickAvatar = "Quick.Add.PickAvatar".AsLocale("Pick an avatar");
    public static readonly LocaleText PickFriend = "Quick.Add.PickFriend".AsLocale("Pick a friend");
    public static readonly LocaleText FindWorld = "Quick.Add.FindWorld".AsLocale("Find a world by name");
    public static readonly LocaleText FindAvatar = "Quick.Add.FindAvatar".AsLocale("Find an avatar by name");
    public static readonly LocaleText FindFriend = "Quick.Add.FindFriend".AsLocale("Find a friend by name");
    public static readonly LocaleText Looking = "Quick.Add.Looking".AsLocale("Looking…");
    public static readonly LocaleText NoWorlds = "Quick.Add.NoWorlds".AsLocale("Worlds you visit or save show up here. Type a name to find any other.");
    public static readonly LocaleText NoAvatars = "Quick.Add.NoAvatars".AsLocale("Avatars in your inventory show up here.");
    public static readonly LocaleText NoFriends = "Quick.Add.NoFriends".AsLocale("Friends you make show up here.");
    public static LocaleText NoMatch(string text) => "Quick.Add.NoMatch".AsLocale("Nothing called \"{0}\".", text);
    public static readonly LocaleText SignInFirst = "Quick.Add.SignIn".AsLocale("Sign in to see what is yours.");
    public static readonly LocaleText CantReach = "Quick.Add.CantReach".AsLocale("Can't be reached right now, try again in a moment.");
    public static readonly LocaleText Full = "Quick.Add.Full".AsLocale("That is as much as your menu can hold. Take something off first.");

    public static readonly LocaleText Social = "Quick.Button.Social".AsLocale("Social");
    public static readonly LocaleText StartWorld = "Quick.Button.StartWorld".AsLocale("Start a world");
    public static readonly LocaleText Desktop = "Quick.Button.Desktop".AsLocale("My desktop");
    public static readonly LocaleText GoHome = "Quick.Button.GoHome".AsLocale("Go home");
    public static readonly LocaleText SitDown = "Quick.Button.SitDown".AsLocale("Sit down");
    public static readonly LocaleText StandUp = "Quick.Button.StandUp".AsLocale("Stand up");
    public static readonly LocaleText Camera = "Quick.Button.Camera".AsLocale("Camera");
    public static readonly LocaleText MuteAll = "Quick.Button.MuteAll".AsLocale("Mute everyone");
    public static readonly LocaleText HearAll = "Quick.Button.HearAll".AsLocale("Hear everyone");
    public static readonly LocaleText Pose = "Quick.Button.Pose".AsLocale("Pose mode");
    public static readonly LocaleText StopPose = "Quick.Button.StopPose".AsLocale("Stop posing");
    public static readonly LocaleText Calibrate = "Quick.Button.Calibrate".AsLocale("Calibrate");
    public static readonly LocaleText Share = "Quick.Button.Share".AsLocale("Share screen");
    public static readonly LocaleText StopShare = "Quick.Button.StopShare".AsLocale("Stop sharing");

    public static readonly LocaleText WorldsHint = "Quick.Button.Worlds.Hint".AsLocale("Find a place to go");
    public static readonly LocaleText AvatarsHint = "Quick.Button.Avatars.Hint".AsLocale("Change how you look");
    public static readonly LocaleText SocialHint = "Quick.Button.Social.Hint".AsLocale("Your friends and where they are");
    public static readonly LocaleText InventoryHint = "Quick.Button.Inventory.Hint".AsLocale("Everything you saved");
    public static readonly LocaleText GroupsHint = "Quick.Button.Groups.Hint".AsLocale("The groups you are in");
    public static readonly LocaleText MessagesHint = "Quick.Button.Messages.Hint".AsLocale("Chats with your friends");
    public static readonly LocaleText PeopleHint = "Quick.Button.People.Hint".AsLocale("Who is in this world with you");
    public static readonly LocaleText PhotosHint = "Quick.Button.Photos.Hint".AsLocale("Pictures you took");
    public static readonly LocaleText StartWorldHint = "Quick.Button.StartWorld.Hint".AsLocale("Open a world of your own");
    public static readonly LocaleText DesktopHint = "Quick.Button.Desktop.Hint".AsLocale("See and use your computer's screen in here");
    public static readonly LocaleText GoHomeHint = "Quick.Button.GoHome.Hint".AsLocale("Back to your own space");
    public static readonly LocaleText RespawnHint = "Quick.Button.Respawn.Hint".AsLocale("Back to where you came in, if you are stuck or lost");
    public static readonly LocaleText SafetyHint = "Quick.Button.Safety.Hint".AsLocale("Mute, block or report someone");
    public static readonly LocaleText SitDownHint = "Quick.Button.SitDown.Hint".AsLocale("Sit in VR, stand at full height");
    public static readonly LocaleText NameplatesHint = "Quick.Button.Nameplates.Hint".AsLocale("Choose whose names you see");
    public static readonly LocaleText CameraHint = "Quick.Button.Camera.Hint".AsLocale("Take the camera out or put it away");
    public static readonly LocaleText MuteAllHint = "Quick.Button.MuteAll.Hint".AsLocale("Turn everybody's voice off, only for you");
    public static readonly LocaleText PoseHint = "Quick.Button.Pose.Hint".AsLocale("Lie down, sit or kneel anywhere");
    public static readonly LocaleText CalibrateHint = "Quick.Button.Calibrate.Hint".AsLocale("Line your body trackers up with your avatar");
    public static readonly LocaleText InviteHint = "Quick.Button.Invite.Hint".AsLocale("Ask friends to come here");
    public static readonly LocaleText ChatHereHint = "Quick.Button.ChatHere.Hint".AsLocale("Write to everyone in this world");
    public static readonly LocaleText ShareHint = "Quick.Button.Share.Hint".AsLocale("Show your computer's screen to the people here");
    public static readonly LocaleText PasteHint = "Quick.Button.Paste.Hint".AsLocale("Pictures, links or text from your clipboard, into this world");
    public static readonly LocaleText LeaveHint = "Quick.Button.Leave.Hint".AsLocale("Close this world and go home");

    public static LocaleText OpensWorld(string name) => "Quick.Pin.World".AsLocale("Open the page of {0}", name);
    public static LocaleText WearsAvatar(string name) => "Quick.Pin.Avatar".AsLocale("Put on {0}", name);
    public static LocaleText OpensFriend(string name) => "Quick.Pin.Friend".AsLocale("See what {0} is up to", name);
}
