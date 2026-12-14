// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Localization;

namespace Lumora.Core;

public static class InventoryLocale
{
    public static readonly LocaleText NotSignedIn = "Inventory.Result.NotSignedIn".AsLocale("Sign in with the profile widget on the workspace to use your inventory.");
    public static readonly LocaleText NoAnswer = "Inventory.Result.NoAnswer".AsLocale("The inventory service did not answer.");
    public static LocaleText FolderHere(string name) => "Inventory.Result.FolderHere".AsLocale("Folder \"{0}\" is here.", name);
    public static readonly LocaleText FolderFailed = "Inventory.Result.FolderFailed".AsLocale("Couldn't make that folder.");
    public static LocaleText RenameShared(string name, string owner)
        => "Inventory.Result.RenameShared".AsLocale("\"{0}\" is shared with you; only {1} can rename it.", name, owner);
    public static LocaleText Renamed(string name) => "Inventory.Result.Renamed".AsLocale("Renamed to \"{0}\".", name);
    public static readonly LocaleText RenameFailed = "Inventory.Result.RenameFailed".AsLocale("Couldn't rename that.");
    public static LocaleText MoveInside(string name) => "Inventory.Result.MoveInside".AsLocale("\"{0}\" can only move inside the inventory it is in.", name);
    public static LocaleText SharedStaysTop(string name)
        => "Inventory.Result.SharedStaysTop".AsLocale("\"{0}\" is shared with you and stays at the top of your inventory.", name);
    public static readonly LocaleText AlreadyThere = "Inventory.Result.AlreadyThere".AsLocale("It is already there.");
    public static readonly LocaleText NotInsideItself = "Inventory.Result.NotInsideItself".AsLocale("A folder cannot go inside itself.");
    public static LocaleText Moved(string name, string place) => "Inventory.Result.Moved".AsLocale("Moved \"{0}\" to {1}.", name, place);
    public static readonly LocaleText MoveFailed = "Inventory.Result.MoveFailed".AsLocale("Couldn't move that.");
    public static LocaleText TakenOut(string name, string owner)
        => "Inventory.Result.TakenOut".AsLocale("\"{0}\" is out of your inventory. {1} still has it.", name, owner);
    public static readonly LocaleText TakeOutFailed = "Inventory.Result.TakeOutFailed".AsLocale("Couldn't take that out.");
    public static readonly LocaleText DeleteFailed = "Inventory.Result.DeleteFailed".AsLocale("Couldn't delete that.");
    public static LocaleText Deleted(string name) => "Inventory.Result.Deleted".AsLocale("Deleted \"{0}\".", name);
    public static readonly LocaleText ItsOwner = "Inventory.Result.ItsOwner".AsLocale("its owner");
    public static readonly LocaleText NothingToSave = "Inventory.Result.NothingToSave".AsLocale("There is nothing to save.");
    public static readonly LocaleText CannotSave = "Inventory.Result.CannotSave".AsLocale("That cannot be saved.");
    public static LocaleText PackFailed(string name, string why) => "Inventory.Result.PackFailed".AsLocale("Couldn't pack \"{0}\": {1}", name, why);
    public static readonly LocaleText NoWorldToSave = "Inventory.Result.NoWorldToSave".AsLocale("There is no world to save.");
    public static readonly LocaleText WorldLoading = "Inventory.Result.WorldLoading".AsLocale("That world hasn't finished loading.");
    public static readonly LocaleText WorldCopyHostOnly = "Inventory.Result.WorldCopyHostOnly".AsLocale("Only the host and co-hosts can save a copy of this world.");
    public static readonly LocaleText WorldSaveHostOnly = "Inventory.Result.WorldSaveHostOnly".AsLocale("Only the host can save changes to this world.");
    public static LocaleText FetchFailed(string name) => "Inventory.Result.FetchFailed".AsLocale("Couldn't fetch \"{0}\".", name);
    public static LocaleText ReadFailedWhy(string name, string why) => "Inventory.Result.ReadFailedWhy".AsLocale("Couldn't read \"{0}\": {1}", name, why);
    public static LocaleText ReadFailed(string name) => "Inventory.Result.ReadFailed".AsLocale("Couldn't read \"{0}\".", name);
    public static readonly LocaleText NoContent = "Inventory.Result.NoContent".AsLocale("That item has no content.");
    public static readonly LocaleText CacheNotUp = "Inventory.Result.CacheNotUp".AsLocale("The local cache isn't up yet.");
    public static readonly LocaleText DownloadFailed = "Inventory.Result.DownloadFailed".AsLocale("The download did not go through.");
    public static LocaleText KeepDownloadFailed(string why) => "Inventory.Result.KeepDownloadFailed".AsLocale("Couldn't keep the download: {0}", why);
    public static LocaleText CopyGone(string name) => "Inventory.Result.CopyGone".AsLocale("The saved copy of \"{0}\" is no longer on this machine.", name);
    public static LocaleText CopyOpenFailed(string why) => "Inventory.Result.CopyOpenFailed".AsLocale("Couldn't open the saved copy: {0}", why);
    public static LocaleText CopyUnreadable(string name, string why)
        => "Inventory.Result.CopyUnreadable".AsLocale("The saved copy of \"{0}\" could not be read: {1}", name, why);
    public static LocaleText SaveFailedOne(string name, string files) => "Inventory.Result.SaveFailedOne".AsLocale("Couldn't save \"{0}\": {1}.", name, files);
    public static LocaleText SaveFailedMany(string name, int count, string files, string more)
        => "Inventory.Result.SaveFailedMany".AsLocale("Couldn't save \"{0}\", {1} files it uses did not go up: {2}{3}.", name, count, files, more);
    public static LocaleText SavedWithoutOne(string name, string files)
        => "Inventory.Result.SavedWithoutOne".AsLocale("Saved \"{0}\" without {1}, which is missing on this machine.", name, files);
    public static LocaleText SavedWithoutMany(string name, int count, string files, string more)
        => "Inventory.Result.SavedWithoutMany".AsLocale("Saved \"{0}\" without {1} files missing on this machine: {2}{3}.", name, count, files, more);
    public static LocaleText AndMore(int count) => "Inventory.Result.AndMore".AsLocale("; and {0} more", count);
    public static readonly LocaleText GiveName = "Inventory.Result.GiveName".AsLocale("Give it a name.");
    public static readonly LocaleText NameTooLong = "Inventory.Result.NameTooLong".AsLocale("That name is too long.");

    public static readonly LocaleText RequestOnlyGroup = "Inventory.Request.OnlyGroup".AsLocale("Only things in a group need a request to delete.");
    public static readonly LocaleText RequestFailed = "Inventory.Request.Failed".AsLocale("Couldn't ask for that to be deleted.");
    public static LocaleText RequestSent(string name)
        => "Inventory.Request.Sent".AsLocale("Asked the group's moderators to delete \"{0}\". It stays until one of them decides.", name);
    public static readonly LocaleText RequestsUnread = "Inventory.Request.Unread".AsLocale("Couldn't read the requests.");
    public static LocaleText RequestDeleted(string name, string asker) => "Inventory.Request.Deleted".AsLocale("Deleted \"{0}\", as {1} asked.", name, asker);
    public static LocaleText RequestGone(string name) => "Inventory.Request.Gone".AsLocale("\"{0}\" was already gone; the request is cleared.", name);
    public static readonly LocaleText RequestClearFailed = "Inventory.Request.ClearFailed".AsLocale("Couldn't clear that request.");
    public static LocaleText RequestWithdrawn(string name) => "Inventory.Request.Withdrawn".AsLocale("You no longer ask to delete \"{0}\".", name);
    public static LocaleText RequestKept(string name) => "Inventory.Request.Kept".AsLocale("Kept \"{0}\"; the request is cleared.", name);

    public static LocaleText NotALink(string prefix) => "Inventory.Share.NotALink".AsLocale("That is not an inventory link. Links start with {0}", prefix);
    public static readonly LocaleText LinkYours = "Inventory.Share.LinkYours".AsLocale("That link is to something of yours already.");
    public static readonly LocaleText SharedFolderAdded = "Inventory.Share.FolderAdded".AsLocale("The shared folder is in your inventory now.");
    public static readonly LocaleText SharedItemAdded = "Inventory.Share.ItemAdded".AsLocale("The shared item is in your inventory now.");
    public static readonly LocaleText NotShared = "Inventory.Share.NotShared".AsLocale("That isn't shared with you, or it isn't shared any more.");
    public static readonly LocaleText FolderGone = "Inventory.Share.FolderGone".AsLocale("The folder you are in is gone.");
    public static readonly LocaleText NothingAtLink = "Inventory.Share.NothingAtLink".AsLocale("Nothing is at that link any more.");
    public static readonly LocaleText LinkAlready = "Inventory.Share.LinkAlready".AsLocale("That link is in your inventory already.");
    public static readonly LocaleText LinkFailed = "Inventory.Share.LinkFailed".AsLocale("Couldn't add that link.");
    public static readonly LocaleText SignInShared = "Inventory.Share.SignIn".AsLocale("Sign in to open shared things.");
    public static readonly LocaleText Unreachable = "Inventory.Share.Unreachable".AsLocale("Couldn't reach it.");
    public static readonly LocaleText FriendsOnly = "Inventory.Share.FriendsOnly".AsLocale("You can only share with your friends.");
    public static readonly LocaleText GroupsOnly = "Inventory.Share.GroupsOnly".AsLocale("You can only share with groups you are in.");
    public static readonly LocaleText OwnerOnly = "Inventory.Share.OwnerOnly".AsLocale("Only its owner, or a group's admins, can share this.");
    public static readonly LocaleText DidNotGoThrough = "Inventory.Share.DidNotGoThrough".AsLocale("That didn't go through.");

    // SHARE CONSENT - xlinka

    public static readonly LocaleText SharedFolderName = "Inventory.Share.SharedFolder".AsLocale("Shared with me");
    public static LocaleText ShareAccepted(string name) => "Inventory.Share.Accepted".AsLocale("\"{0}\" is in Shared with me now.", name);
    public static LocaleText ShareDeclined(string name) => "Inventory.Share.Declined".AsLocale("Said no to \"{0}\".", name);
    public static LocaleText SharerBlocked(string name) => "Inventory.Share.Blocked".AsLocale("{0} can't share with you any more.", name);
    public static LocaleText SharerUnblocked(string name) => "Inventory.Share.Unblocked".AsLocale("{0} can share with you again.", name);
    public static readonly LocaleText ShareGone = "Inventory.Share.Gone".AsLocale("That share isn't waiting any more.");
    public static readonly LocaleText TooManyShares = "Inventory.Share.TooMany".AsLocale("That's a lot of sharing at once. Try again in a while.");
    public static readonly LocaleText IncomingUnread = "Inventory.Share.IncomingUnread".AsLocale("Couldn't read what's waiting for you.");
    // for a notice when one arrives, or for what was already waiting at sign in
    public static LocaleText WantsToShare(string sender, string name)
        => "Inventory.Share.Wants".AsLocale("{0} wants to share \"{1}\" with you", sender, name);
    public static LocaleText SharesWaiting(int count)
        => "Inventory.Share.Waiting".AsLocale("{0, plural, one {# share is waiting for your yes} other {# shares are waiting for your yes}}", count);

    public static readonly LocaleText OutOfSpace = "Inventory.Sync.OutOfSpace".AsLocale("Out of space");
    public static LocaleText UploadingVariants(string variants) => "Inventory.Sync.Variants".AsLocale("Uploading variants ({0})", variants);
    public static LocaleText Syncing(int count) => "Inventory.Sync.Syncing".AsLocale("{0, plural, one {Syncing # item} other {Syncing # items}}", count);
    public static LocaleText SyncingPercent(int count, int percent)
        => "Inventory.Sync.SyncingPercent".AsLocale("{0, plural, one {Syncing # item} other {Syncing # items}} ({1}%)", count, percent);
    public static LocaleText SyncError(string why) => "Inventory.Sync.Error".AsLocale("Sync error: {0}", why);
    public static readonly LocaleText SaveDidNotGoUp = "Inventory.Sync.SaveNotUp".AsLocale("a save did not go up");
    public static readonly LocaleText AllSynced = "Inventory.Sync.AllSynced".AsLocale("Up to date");
    public static readonly LocaleText StillSigningIn = "Inventory.Sync.StillSigningIn".AsLocale("Still signing in. Try again in a moment.");
    public static LocaleText KeepFailed(string name) => "Inventory.Sync.KeepFailed".AsLocale("Couldn't keep \"{0}\" on this machine.", name);
    public static readonly LocaleText SaveNotUp = "Inventory.Sync.SaveDidNotGoUp".AsLocale("The save did not go up.");
    public static readonly LocaleText PictureNotUp = "Inventory.Sync.PictureNotUp".AsLocale("Its picture did not go up.");
    public static readonly LocaleText ItemRefused = "Inventory.Sync.ItemRefused".AsLocale("The item was refused.");
}
