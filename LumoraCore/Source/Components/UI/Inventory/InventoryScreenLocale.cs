// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Localization;

namespace Lumora.Core.Components.UI;

internal static class InventoryScreenLocale
{
    // SIDEBAR

    public static readonly LocaleText NewFolder = "Inventory.Sidebar.NewFolder".AsLocale("+ Folder");
    public static readonly LocaleText AddLink = "Inventory.Sidebar.AddLink".AsLocale("+ Link");
    public static LocaleText SidebarRequests(int count) => "Inventory.Sidebar.Requests".AsLocale("{0, plural, one {# delete request} other {# delete requests}}", count);
    public static readonly LocaleText Review = "Inventory.Sidebar.Review".AsLocale("Review");

    public static readonly LocaleText ShowAll = "Inventory.Show.All".AsLocale("All");
    public static readonly LocaleText ShowWorlds = "Inventory.Show.Worlds".AsLocale("Worlds");
    public static readonly LocaleText ShowItems = "Inventory.Show.Items".AsLocale("Items");
    public static readonly LocaleText ShowAvatars = "Inventory.Show.Avatars".AsLocale("Avatars");

    // KINDS

    public static readonly LocaleText KindFolder = "Inventory.Kind.Folder".AsLocale("Folder");
    public static readonly LocaleText KindWorld = "Inventory.Kind.World".AsLocale("World");
    public static readonly LocaleText KindAvatar = "Inventory.Kind.Avatar".AsLocale("Avatar");
    public static readonly LocaleText KindImage = "Inventory.Kind.Image".AsLocale("Image");
    public static readonly LocaleText KindItem = "Inventory.Kind.Item".AsLocale("Item");

    // THE BAR

    public static readonly LocaleText Up = "Inventory.Action.Up".AsLocale("Up");
    public static readonly LocaleText Cancel = InventoryFolderLocale.Cancel;
    public static readonly LocaleText Confirm = "Modal.Confirm".AsLocale("Confirm");
    public static readonly LocaleText Ok = "Modal.OK".AsLocale("OK");
    public static readonly LocaleText SaveHeld = "Inventory.Action.SaveHeld".AsLocale("Save held");
    public static readonly LocaleText SaveHeldToMine = "Inventory.Action.SaveHeldToMine".AsLocale("Save held to mine");
    public static readonly LocaleText SaveAvatar = "Inventory.Action.SaveAvatar".AsLocale("Save avatar");
    public static readonly LocaleText SaveAvatarToMine = "Inventory.Action.SaveAvatarToMine".AsLocale("Save avatar to mine");
    public static readonly LocaleText SaveAvatarAsk = "Inventory.SaveAvatar.Ask".AsLocale("Save your changes?");
    public static LocaleText SaveAvatarAskBody(string name) => "Inventory.SaveAvatar.Ask.Body".AsLocale(
        "You're wearing \"{0}\" from your inventory. Update it, or leave it as it is and save a second one", name);
    public static readonly LocaleText SaveAvatarUpdate = "Inventory.SaveAvatar.Update".AsLocale("Update it");
    public static readonly LocaleText SaveAvatarSecond = "Inventory.SaveAvatar.Second".AsLocale("Save a second one");
    public static readonly LocaleText Pick = "Inventory.Action.Pick".AsLocale("Pick");
    public static readonly LocaleText Move = "Inventory.Action.Move".AsLocale("Move");
    public static readonly LocaleText Open = "Inventory.Action.Open".AsLocale("Open");
    public static readonly LocaleText Remove = "Inventory.Action.Remove".AsLocale("Remove");
    public static readonly LocaleText Rename = "Inventory.Action.Rename".AsLocale("Rename");
    public static readonly LocaleText CopyLink = "Inventory.Action.CopyLink".AsLocale("Copy link");
    public static readonly LocaleText Share = "Inventory.Action.Share".AsLocale("Share");
    public static readonly LocaleText Sharing = "Inventory.Action.Sharing".AsLocale("Sharing");
    public static readonly LocaleText SpawnLink = "Inventory.Action.SpawnLink".AsLocale("Spawn link");
    public static readonly LocaleText Equip = "Inventory.Action.Equip".AsLocale("Equip");
    public static readonly LocaleText Spawn = "Inventory.Action.Spawn".AsLocale("Spawn");
    public static readonly LocaleText Orb = "Inventory.Action.Orb".AsLocale("Orb");
    public static readonly LocaleText TakeBackRequest = "Inventory.Action.TakeBackRequest".AsLocale("Take back request");
    public static readonly LocaleText DeleteAsked = "Inventory.Action.DeleteAsked".AsLocale("Delete asked");
    public static readonly LocaleText AskToDelete = "Inventory.Action.AskToDelete".AsLocale("Ask to delete");
    // a group item or world this account's role in the group may not spawn or open
    public static readonly LocaleText RoleLocked = "Inventory.Action.RoleLocked".AsLocale("Not for your role");
    public static LocaleText RoleLockedWorld(string name) => "Inventory.Status.RoleLockedWorld".AsLocale(
        "Your role in this group cannot open \"{0}\". Its admins choose who can.", name);
    public static LocaleText RoleLockedItem(string name) => "Inventory.Status.RoleLockedItem".AsLocale(
        "Your role in this group cannot spawn \"{0}\". Its admins choose who can.", name);
    public static readonly LocaleText Delete = "Inventory.Action.Delete".AsLocale("Delete");
    public static readonly LocaleText Done = "Inventory.Action.Done".AsLocale("Done");
    public static readonly LocaleText Search = "Inventory.Search.Prompt".AsLocale("Search");
    public static readonly LocaleText TypeToSearch = "Inventory.Search.Typing".AsLocale("Type to search");
    public static LocaleText Moving(string name) => "Inventory.Bar.Moving".AsLocale("Moving \"{0}\": press a folder, a step in the rail, or Up", name);

    public static readonly LocaleText SortAToZ = "Inventory.Sort.AToZ".AsLocale("A to Z");
    public static readonly LocaleText SortZToA = "Inventory.Sort.ZToA".AsLocale("Z to A");
    public static readonly LocaleText SortNewest = "Inventory.Sort.Newest".AsLocale("Newest");
    public static readonly LocaleText SortOldest = "Inventory.Sort.Oldest".AsLocale("Oldest");
    public static readonly LocaleText SortByType = "Inventory.Sort.ByType".AsLocale("By type");

    // STATUS LINE

    public static readonly LocaleText Failed = "Inventory.Status.Failed".AsLocale("That did not work.");
    public static readonly LocaleText Loading = "Inventory.Status.Loading".AsLocale("Loading…");
    public static readonly LocaleText Working = "Inventory.Status.Working".AsLocale("Working…");
    public static readonly LocaleText NoWorldManager = "Inventory.Status.NoWorldManager".AsLocale("The world manager isn't up yet.");
    public static LocaleText DeleteAskedBy(string who) => "Inventory.Status.DeleteAskedBy".AsLocale("{0} asked for this to be deleted.", who);
    public static LocaleText LinkCardPlaced(string name)
        => "Inventory.Status.LinkCardPlaced".AsLocale("A link card for \"{0}\" is in front of you. Whoever it is shared with can open it or keep it.", name);
    public static LocaleText LinkCardRefused(string why) => "Inventory.Status.LinkCardRefused".AsLocale("Couldn't place a link card: {0}.", why);
    public static readonly LocaleText PickToMove = "Inventory.Status.PickToMove".AsLocale("Press the folder, item or world you want to move.");
    public static LocaleText PutBack(string button) => "Inventory.Status.PutBack".AsLocale("{0} puts it back.", button);
    public static readonly LocaleText EscapePutsBack = "Inventory.Status.EscapePutsBack".AsLocale("Escape puts it back.");
    public static LocaleText InFront(string name) => "People.Spawned".AsLocale("\"{0}\" is in front of you.", name);
    public static LocaleText CouldNotLoad(string name) => "Inventory.Status.CouldNotLoad".AsLocale("Couldn't load \"{0}\".", name);
    public static readonly LocaleText NothingToWear = "Inventory.Status.NothingToWear".AsLocale("There is nothing to wear it on here.");
    public static LocaleText Wearing(string name) => "Inventory.Status.Wearing".AsLocale("Wearing \"{0}\".", name);
    public static LocaleText WouldNotGoOn(string name) => "Inventory.Status.WouldNotGoOn".AsLocale("\"{0}\" would not go on.", name);
    public static LocaleText WouldNotEquip(string name) => "Inventory.Status.WouldNotEquip".AsLocale("\"{0}\" is in front of you, but it would not equip.", name);
    public static LocaleText Opened(string name) => "Inventory.Status.Opened".AsLocale("Opened \"{0}\".", name);
    public static LocaleText CouldNotOpen(string name) => "Inventory.Status.CouldNotOpen".AsLocale("Couldn't open \"{0}\".", name);
    public static readonly LocaleText NoSpawning = "People.Spawn.Refused".AsLocale("This world does not let you spawn items.");
    public static LocaleText OrbPlaced(string name) => "Inventory.Status.OrbPlaced".AsLocale("Orb for \"{0}\" is in front of you.", name);
    public static LocaleText OrbRefused(string why) => "Inventory.Status.OrbRefused".AsLocale("Couldn't place that orb: {0}.", why);
    public static readonly LocaleText Refused = "Inventory.Status.Refused".AsLocale("refused");
    public static LocaleText Fetching(string name) => "Inventory.Status.Fetching".AsLocale("Fetching \"{0}\"…", name);
    public static readonly LocaleText DownloadFailed = "Inventory.Status.DownloadFailed".AsLocale("The download did not go through.");
    public static readonly LocaleText WorldGone = "Inventory.Status.WorldGone".AsLocale("That world is gone.");
    public static LocaleText NoLongerShared(string owner, string name)
        => "Inventory.Status.NoLongerShared".AsLocale("{0} no longer shares \"{1}\". Remove it to tidy up.", owner, name);
    public static readonly LocaleText CopyFailed = "Inventory.Status.CopyFailed".AsLocale("Couldn't copy that link.");
    public static readonly LocaleText LinkCopied = "Inventory.Status.LinkCopied".AsLocale("Link copied. Whoever it is shared with can paste it with + Link.");

    public static LocaleText ConfirmAskGroup(string name)
        => "Inventory.Confirm.AskGroup".AsLocale("Press Confirm to ask the group's moderators to delete \"{0}\".", name);
    public static LocaleText ConfirmTakeOut(string name, string owner)
        => "Inventory.Confirm.TakeOut".AsLocale("Press Confirm to take \"{0}\" out of your inventory. {1} keeps it.", name, owner);
    public static LocaleText ConfirmDeleteFolder(string name)
        => "Inventory.Confirm.DeleteFolder".AsLocale("Press Confirm to delete \"{0}\" and everything in it.", name);
    public static LocaleText ConfirmDelete(string name) => "Inventory.Confirm.Delete".AsLocale("Press Confirm to delete \"{0}\".", name);

    // SAVING

    public static readonly LocaleText NothingHeld = "Inventory.Save.NothingHeld".AsLocale("Nothing in your hands. Grab something first.");
    public static readonly LocaleText NotSaveable = "Inventory.Save.NotSaveable".AsLocale("marked not saveable");
    public static readonly LocaleText NotAllowed = "Inventory.Save.NotAllowed".AsLocale("not allowed");
    public static LocaleText NothingSaved(string why) => "Inventory.Save.NothingSaved".AsLocale("Nothing could be saved: {0}.", why);
    public static LocaleText Saving(int count) => "Inventory.Save.Saving".AsLocale("{0, plural, one {Saving # item…} other {Saving # items…}}", count);
    public static LocaleText SavedHere(int count) => "Inventory.Save.SavedHere".AsLocale("{0, plural, one {Saved # item here.} other {Saved # items here.}}", count);
    public static LocaleText NoticeCount(string notice, int count)
        => "Inventory.Save.NoticeCount".AsLocale("{0}: {1, plural, one {# item} other {# items}}.", notice, count);
    public static LocaleText SavedToInventory(int count)
        => "Inventory.Save.SavedToInventory".AsLocale("{0, plural, one {Saved # item to your inventory.} other {Saved # items to your inventory.}}", count);
    public static LocaleText OneFailed(string why) => "Inventory.Save.OneFailed".AsLocale("One failed: {0}", why);
    public static LocaleText SomeRefused(int count, string why)
        => "Inventory.Save.Refused".AsLocale("{0, plural, one {One was refused: {1}.} other {# were refused: {1}.}}", count, why);
    public static readonly LocaleText NoAvatar = "Inventory.Save.NoAvatar".AsLocale("You are not wearing an avatar.");
    public static LocaleText AvatarRefused(string why) => "Inventory.Save.AvatarRefused".AsLocale("That avatar can't be saved: {0}.", why);
    public static readonly LocaleText SavingAvatar = "Inventory.Save.SavingAvatar".AsLocale("Saving your avatar…");


    public static LocaleText DescribeFolder(string name, int count)
        => "Inventory.Describe.Folder".AsLocale("{0} · folder · {1, plural, one {# thing inside} other {# things inside}}", name, count);
    // kind = world, avatar, image or item
    public static LocaleText DescribeItem(string name, string kind, string when, string size)
        => "Inventory.Describe.Item".AsLocale("{0} · {1, select, world {world} avatar {avatar} image {image} other {item}} · {2} · {3}", name, kind, when, size);
    public static LocaleText SavedBy(string who) => "Inventory.Describe.SavedBy".AsLocale("saved by {0}", who);
    public static LocaleText AskedToDelete(string who) => "Inventory.Describe.AskedToDelete".AsLocale("{0} asked to delete it", who);
    public static LocaleText NoLongerShares(string owner) => "Inventory.Describe.NoLongerShares".AsLocale("{0} no longer shares it", owner);
    public static LocaleText SharedBy(string owner) => "Inventory.Describe.SharedBy".AsLocale("shared by {0}", owner);
    public static LocaleText SharedByVia(string owner, string group) => "Inventory.Describe.SharedByVia".AsLocale("shared by {0} with {1}", owner, group);
    public static readonly LocaleText DescribePublic = "Inventory.Describe.Public".AsLocale("anyone with the link can see it");
    public static LocaleText SharedWith(int count) => "Inventory.Describe.SharedWith".AsLocale("shared with {0}", count);

    public static readonly LocaleText SignedOut = "Inventory.Listing.SignedOut.Menu".AsLocale("Sign in to see your inventory.");
    public static readonly LocaleText TitleAll = "Inventory.Title.All".AsLocale("Everything");
    public static readonly LocaleText PagePrevious = "Inventory.Page.Previous".AsLocale("Page before");
    public static readonly LocaleText PageNext = "Inventory.Page.Next".AsLocale("Next page");
    public static LocaleText Matches(int count, string query) => "Inventory.Listing.Matches".AsLocale("{0} match \"{1}\"", count, query);
    public static readonly LocaleText NothingSavedYet = "Inventory.Listing.NothingSaved".AsLocale("Nothing saved yet. Save what you hold or wear, or a world from the Session tab.");
    public static readonly LocaleText FolderEmpty = "Inventory.Listing.Empty".AsLocale("This folder is empty.");
    public static LocaleText Folders(int count) => "Inventory.Listing.Folders".AsLocale("{0, plural, one {# folder} other {# folders}}", count);
    public static LocaleText Items(int count) => "Inventory.Listing.Items".AsLocale("{0, plural, one {# item} other {# items}}", count);
    public static LocaleText Worlds(int count) => "Inventory.Listing.Worlds".AsLocale("{0, plural, one {# world} other {# worlds}}", count);

    // NAME DIALOG

    public static LocaleText RenameTitle(string name) => "Inventory.Dialog.Rename".AsLocale("Rename \"{0}\"", name);
    public static LocaleText AddLinkTitle(string where) => "Inventory.Dialog.AddLink".AsLocale("Paste a shared link into {0}", where);
    public static LocaleText NewFolderTitle(string where) => "Inventory.Dialog.NewFolder".AsLocale("New folder in {0}", where);
    public static readonly LocaleText NameHint = "Inventory.Dialog.Name".AsLocale("Name");

    // WHERE YOU ARE, AND WHAT IT LETS YOU DO

    // what = move, folder or rename
    public static LocaleText RefusalLocked(string place, string what)
        => "Inventory.Refusal.Locked".AsLocale("{0}'s storage is locked, so {1, select, move {nothing here can be moved} folder {no folder can go in it} other {nothing here can be renamed}}.", place, what);
    public static LocaleText RefusalNoStorage(string place, string what)
        => "Inventory.Refusal.NoStorage".AsLocale("No storage set for you in {0}, so {1, select, move {nothing here can be moved} folder {no folder can go in it} other {nothing here can be renamed}}. Its owner can give you a share.", place, what);
    public static LocaleText RefusalViewOnly(string folder, string what)
        => "Inventory.Refusal.ViewOnly".AsLocale("\"{0}\" is view only for you, so {1, select, move {nothing here can be moved} folder {no folder can go in it} other {nothing here can be renamed}}.", folder, what);
    public static LocaleText FolderViewOnly(string folder) => "Inventory.Refusal.FolderViewOnly".AsLocale("\"{0}\" is view only for you.", folder);

    public static LocaleText GroupViewOnly(string group) => "Inventory.Group.ViewOnly".AsLocale("{0} is view only for you.", group);
    public static LocaleText GroupLocked(string group) => "Inventory.Group.Locked".AsLocale("{0}'s storage is locked: its owner's support has lapsed.", group);
    public static LocaleText GroupNoStorage(string group) => "Inventory.Group.NoStorage".AsLocale("No storage set for you in {0}.", group);
    public static LocaleText GroupPoolFull(string group) => "Inventory.Group.PoolFull".AsLocale("{0}'s shared storage is full.", group);
    public static LocaleText GroupShareFull(string group) => "Inventory.Group.ShareFull".AsLocale("Your share of {0} is full.", group);

    public static readonly LocaleText NoteLocked = "Inventory.Group.Note.Locked".AsLocale("locked");
    public static readonly LocaleText NoteViewOnly = "Inventory.Group.Note.ViewOnly".AsLocale("view only");
    public static readonly LocaleText NoteNoStorage = "Inventory.Group.Note.NoStorage".AsLocale("no storage");
    public static readonly LocaleText NoteFull = "Inventory.Group.Note.Full".AsLocale("full");
    public static readonly LocaleText NoteGrace = "Inventory.Group.Note.Grace".AsLocale("grace");
    // role as the group service names it, lowered = what shows for a role this line doesn't know
    public static LocaleText NoteRole(string role, string lowered)
        => "Inventory.Group.Note.Role".AsLocale("{0, select, Owner {owner} Admin {admin} Moderator {moderator} Builder {builder} Member {member} other {{1}}}", role, lowered);

    public static readonly LocaleText ChipGroup = "Inventory.Chip.Group".AsLocale("Group");
    public static readonly LocaleText ChipGroupLocked = "Inventory.Chip.GroupLocked".AsLocale("Group · locked");
    public static readonly LocaleText ChipGroupNoStorage = "Inventory.Chip.GroupNoStorage".AsLocale("Group · no storage");
    public static readonly LocaleText ChipGroupViewOnly = "Inventory.Chip.GroupViewOnly".AsLocale("Group · view only");
    public static LocaleText ChipOwnerCanSave(string owner) => "Inventory.Chip.OwnerCanSave".AsLocale("{0}'s · can save", owner);
    public static LocaleText ChipOwnerViewOnly(string owner) => "Inventory.Chip.OwnerViewOnly".AsLocale("{0}'s · view only", owner);

    public static readonly LocaleText PlaceLocked = "Inventory.Place.Locked".AsLocale("locked: its owner's support has lapsed, so nothing new can go in. What is here stays.");
    public static LocaleText PlaceGraceOn(string date) => "Inventory.Place.GraceOn".AsLocale("storage locks {0} unless its owner's support resumes", date);
    public static readonly LocaleText PlaceGraceSoon = "Inventory.Place.GraceSoon".AsLocale("storage locks soon unless its owner's support resumes");
    public static readonly LocaleText PlaceViewOnly = "Inventory.Place.ViewOnly".AsLocale("view only for you");
    public static readonly LocaleText PlaceNoStorage = "Inventory.Place.NoStorage".AsLocale("no storage set for you here: browse and spawn, and saves go to your inventory");
    public static LocaleText PlacePool(string used, string total) => "Inventory.Place.Pool".AsLocale("group pool: {0} of {1}", used, total);
    public static LocaleText PlaceShare(string used, string total) => "Inventory.Place.Share".AsLocale("your share: {0} of {1}", used, total);
    public static readonly LocaleText PlaceSavesHere = "Inventory.Place.SavesHere".AsLocale("saves land here");
    public static readonly LocaleText PlaceNoStorageOfYours = "Inventory.Place.NoStorageOfYours".AsLocale("no storage of yours here");
    public static LocaleText PlaceSharedCanSave(string owner) => "Inventory.Place.SharedCanSave".AsLocale("{0} shares this with you; saves land here", owner);
    public static LocaleText PlaceSharedLook(string owner) => "Inventory.Place.SharedLook".AsLocale("{0} shares this with you to look at", owner);

    // SHARING

    public static LocaleText SharedPublic(string name) => "Inventory.Share.Done.Public".AsLocale("Anyone with the link can see \"{0}\".", name);
    public static LocaleText SharedWithName(string name, string who) => "Inventory.Share.Done.Shared".AsLocale("Shared \"{0}\" with {1}.", name, who);
    public static readonly LocaleText LinkIsOff = "Inventory.Share.Done.LinkOff".AsLocale("The link is off.");
    public static LocaleText TakenBack(string who, string name) => "Inventory.Share.Done.TakenBack".AsLocale("{0} can no longer reach \"{1}\".", who, name);
    public static LocaleText Stopped(string name) => "Inventory.Share.Done.Stopped".AsLocale("\"{0}\" is no longer shared.", name);
    public static readonly LocaleText Anyone = "Inventory.Share.Anyone".AsLocale("Anyone with the link");
    public static LocaleText ShareTitle(string name) => "Inventory.Share.Title".AsLocale("Share \"{0}\"", name);
    public static readonly LocaleText SpawnCard = "Inventory.Share.SpawnCard".AsLocale("Spawn link card");
    public static readonly LocaleText ShareSubFolder = "Inventory.Share.Sub.Folder".AsLocale("Everything inside it goes along, and anything saved in it later.");
    public static readonly LocaleText ShareSubItem = "Inventory.Share.Sub.Item".AsLocale("Who can see it, spawn it and keep a copy.");
    public static readonly LocaleText ReachHeading = "Inventory.Share.Section.Reach".AsLocale("Who can reach it");
    public static LocaleText More(int count) => "Inventory.Share.More".AsLocale("and {0} more", count);
    public static readonly LocaleText AskingReach = "Inventory.Share.Asking".AsLocale("Asking who can reach it…");
    public static readonly LocaleText GroupRowNote = "Inventory.Share.GroupNote".AsLocale("builders save, members look");
    public static readonly LocaleText MeMark = "Inventory.Share.Me".AsLocale("Me");
    public static readonly LocaleText You = "Inventory.Share.You".AsLocale("You");
    public static readonly LocaleText OwnerNote = "Inventory.Share.Owner".AsLocale("owner");
    public static readonly LocaleText GroupNote = "Inventory.Share.Group".AsLocale("group");
    public static readonly LocaleText CanSave = "Inventory.Share.CanSave".AsLocale("Can save");
    public static readonly LocaleText CanLook = "Inventory.Share.CanLook".AsLocale("Can look");
    // access = write or read
    public static LocaleText Inherited(string who, string access, string from)
        => "Inventory.Share.Inherited".AsLocale("{0} · {1, select, write {can save} other {can look}}, through \"{2}\"", who, access, from);
    public static readonly LocaleText WithHeading = "Inventory.Share.Section.With".AsLocale("Share with");
    public static readonly LocaleText TabFriends = "Inventory.Share.Tab.Friends".AsLocale("Friends");
    public static readonly LocaleText TabGroups = "Inventory.Share.Tab.Groups".AsLocale("Groups");
    public static readonly LocaleText TheyCanSave = "Inventory.Share.TheyCanSave".AsLocale("They can save");
    public static readonly LocaleText TheyCanLook = "Inventory.Share.TheyCanLook".AsLocale("They can look");
    public static readonly LocaleText NoFriends = "Inventory.Share.NoFriends".AsLocale("No friends yet. Add some in the Friends window.");
    public static readonly LocaleText AllFriends = "Inventory.Share.AllFriends".AsLocale("Every friend can reach it already.");
    public static readonly LocaleText NoGroups = "Inventory.Share.NoGroups".AsLocale("You are in no groups.");
    public static readonly LocaleText AllGroups = "Inventory.Share.AllGroups".AsLocale("Every group of yours can reach it already.");
    public static readonly LocaleText StopSharing = "Inventory.Share.Stop".AsLocale("Stop sharing");
    public static readonly LocaleText LinkOn = "Inventory.Share.LinkOn".AsLocale("Turn the link on");
    public static readonly LocaleText LinkOff = "Inventory.Share.LinkOff".AsLocale("Link off");

    // DELETE REQUESTS

    public static readonly LocaleText RequestsTitle = "Inventory.Requests.Title".AsLocale("Delete requests");
    public static LocaleText RequestsSub(string group)
        => "Inventory.Requests.Sub".AsLocale("{0}: its builders asked for these to go. Approve deletes for good; Deny keeps them.", group);
    public static readonly LocaleText AskingGroup = "Inventory.Requests.Asking".AsLocale("Asking the group…");
    public static readonly LocaleText NothingWaiting = "Inventory.Requests.None".AsLocale("Nothing is waiting. Everything asked for has been decided.");
    public static LocaleText Waiting(int count) => "Inventory.Requests.Waiting".AsLocale("{0, plural, one {# request waiting} other {# requests waiting}}", count);
    public static LocaleText Page(int page, int pages) => "Inventory.Requests.Page".AsLocale("page {0} of {1}", page, pages);
    public static LocaleText AskedBy(string who, string when) => "Inventory.Requests.AskedBy".AsLocale("asked by {0} · {1}", who, when);
    public static readonly LocaleText AtTop = "Inventory.Requests.AtTop".AsLocale("at the top");
    public static readonly LocaleText Approve = "Inventory.Requests.Approve".AsLocale("Approve");
    public static readonly LocaleText Deny = "Inventory.Requests.Deny".AsLocale("Deny");

    // INCOMING SHARES - xlinka

    public static readonly LocaleText Incoming = "Inventory.Incoming.Title".AsLocale("Incoming");
    public static readonly LocaleText IncomingSub
        = "Inventory.Incoming.Sub".AsLocale("Shared with you and waiting for your yes. Accepted ones go in Shared with me, yours to move anywhere.");
    public static readonly LocaleText IncomingAsking = "Inventory.Incoming.Asking".AsLocale("Looking for shares…");
    public static readonly LocaleText IncomingNone = "Inventory.Incoming.None".AsLocale("Nothing is waiting for you.");
    public static LocaleText IncomingWaiting(int count)
        => "Inventory.Incoming.Waiting".AsLocale("{0, plural, one {# share waiting} other {# shares waiting}}", count);
    public static LocaleText IncomingWhen(string when) => "Inventory.Incoming.When".AsLocale("· {0}", when);
    public static LocaleText IncomingThrough(string group) => "Inventory.Incoming.Through".AsLocale("· through {0}", group);
    public static LocaleText IncomingOwner(string owner) => "Inventory.Incoming.Owner".AsLocale("· {0}'s", owner);
    public static readonly LocaleText Accept = "Inventory.Incoming.Accept".AsLocale("Accept");
    public static readonly LocaleText Decline = "Inventory.Incoming.Decline".AsLocale("Decline");
    public static readonly LocaleText Block = "Inventory.Incoming.Block".AsLocale("Block");
    public static LocaleText ConfirmBlock(string name)
        => "Inventory.Incoming.ConfirmBlock".AsLocale("Press Block again and nothing {0} shares reaches you.", name);
    public static readonly LocaleText BlockedHeading = "Inventory.Incoming.BlockedHeading".AsLocale("Blocked from sharing");
    public static readonly LocaleText NoneBlocked = "Inventory.Incoming.NoneBlocked".AsLocale("Nobody. Block someone from a request above.");
    public static readonly LocaleText Unblock = "Inventory.Incoming.Unblock".AsLocale("Unblock");
    public static LocaleText MoreBlocked(int count) => "Inventory.Incoming.MoreBlocked".AsLocale("+{0} more", count);

    // the owner's share panel, a decline and a block both read not accepted
    public static readonly LocaleText StatusPending = "Inventory.Share.Status.Pending".AsLocale("Pending");
    public static readonly LocaleText StatusAccepted = "Inventory.Share.Status.Accepted".AsLocale("Accepted");
    public static readonly LocaleText StatusNotAccepted = "Inventory.Share.Status.NotAccepted".AsLocale("Not accepted");
    public static LocaleText GroupTook(int count) => "Inventory.Share.Status.GroupTook".AsLocale("group · {0} accepted", count);

    // CARDS

    public static LocaleText CardDeleteAsked(string who) => "Inventory.Card.DeleteAsked".AsLocale("delete asked · {0}", who);
    public static readonly LocaleText CardNoLongerShared = "Inventory.Card.NoLongerShared".AsLocale("no longer shared");
    // access = write or read
    public static LocaleText CardLink(string owner, string access)
        => "Inventory.Card.Link".AsLocale("{0} · {1, select, write {can save} other {view only}}", owner, access);
    public static LocaleText CardInside(int count) => "Inventory.Card.Inside".AsLocale("{0, plural, one {# thing inside} other {# things inside}}", count);
    public static LocaleText CardInPath(string path) => "Inventory.Card.InPath".AsLocale("in {0}", path);
    public static LocaleText CardBy(string who, string size) => "Inventory.Card.By".AsLocale("by {0} · {1}", who, size);
    public static readonly LocaleText BadgeLink = "Inventory.Card.Badge.Link".AsLocale("Link");
    public static readonly LocaleText BadgeShared = "Inventory.Card.Badge.Shared".AsLocale("Shared");
    public static readonly LocaleText BadgePublic = "Inventory.Card.Badge.Public".AsLocale("Public");

    // FAVOURITES, kind picks the words and noun is what shows for a kind the line doesn't know

    public static LocaleText FavouriteAdd(FavouriteKind kind)
        => "Inventory.Favourite.Add".AsLocale("Favourite {0, select, Avatar {avatar} Home {home} VideoPlayer {video player} AudioPlayer {audio player} Portal {portal} WorldOrb {world orb} Camera {camera} Mirror {mirror} Inspector {inspector} Keyboard {keyboard} other {{1}}}",
            kind.ToString(), kind.Noun());
    public static LocaleText FavouriteRemove(FavouriteKind kind)
        => "Inventory.Favourite.Remove".AsLocale("Unfavourite {0, select, Avatar {avatar} Home {home} VideoPlayer {video player} AudioPlayer {audio player} Portal {portal} WorldOrb {world orb} Camera {camera} Mirror {mirror} Inspector {inspector} Keyboard {keyboard} other {{1}}}",
            kind.ToString(), kind.Noun());
    public static LocaleText ClearedAvatar(string name)
        => "Inventory.Favourite.Cleared.Avatar".AsLocale("\"{0}\" is no longer your favourite avatar. You arrive in the default one.", name);
    public static LocaleText ClearedHome(string name)
        => "Inventory.Favourite.Cleared.Home".AsLocale("\"{0}\" is no longer your favourite home. Signing in keeps you in your home space.", name);
    public static LocaleText ClearedOther(string name, FavouriteKind kind)
        => "Inventory.Favourite.Cleared.Other".AsLocale("\"{0}\" is no longer your favourite {1, select, VideoPlayer {video player} AudioPlayer {audio player} Portal {portal} WorldOrb {world orb} Camera {camera} Mirror {mirror} Inspector {inspector} Keyboard {keyboard} other {{2}}}. The built-in one is back.",
            name, kind.ToString(), kind.Noun());
    public static readonly LocaleText FavouriteSignIn = "Inventory.Favourite.SignIn".AsLocale("Sign in to keep favourites.");
    public static LocaleText SetAvatar(string name)
        => "Inventory.Favourite.Set.Avatar".AsLocale("\"{0}\" is your favourite avatar. You wear it when you arrive in a world.", name);
    public static LocaleText SetHome(string name)
        => "Inventory.Favourite.Set.Home".AsLocale("\"{0}\" is your favourite home. It opens when you sign in.", name);
    public static LocaleText SetOther(string name, FavouriteKind kind)
        => "Inventory.Favourite.Set.Other".AsLocale("\"{0}\" is your favourite {1, select, VideoPlayer {video player} AudioPlayer {audio player} Portal {portal} WorldOrb {world orb} Camera {camera} Mirror {mirror} other {{2}}}. Making {1, select, VideoPlayer {a video player} AudioPlayer {an audio player} Portal {a portal} WorldOrb {a world orb} Camera {a camera} Mirror {a mirror} other {a {2}}} makes this one.",
            name, kind.ToString(), kind.Noun());

    // PICKER

    public static LocaleText ImageUnreadable(string name) => "Inventory.Picker.ImageUnreadable".AsLocale("Couldn't read the image of \"{0}\".", name);
    // kind as the item record has it
    public static LocaleText PickerMeta(string kind, string size)
        => "Inventory.Picker.Meta".AsLocale("{0, select, World {World} Avatar {Avatar} Image {Image} Object {Object} other {{0}}}  {1}", kind, size);
}
