// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Net;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Lumora.Nexus.Cloud.Cdn;

namespace Lumora.Core;

public static partial class Inventory
{
    public const string LinkPrefix = "lumora-inventory:";
    public const string ShareUser = "user";
    public const string ShareGroup = "group";
    public const string SharePublic = "public";
    // top row of every inventory, leads into the game's own library
    public const string ShareLibrary = "library";
    public const string LibraryId = LumoraClient.InventoryLibrary;
    public const string AccessRead = "read";
    public const string AccessWrite = "write";

    private static readonly Regex LinkPattern = new(@"^lumora-inventory:([A-Za-z0-9-]{3,80})/(folder|item)/([A-Za-z0-9-]{8,64})$", RegexOptions.Compiled);

    public static string? LinkText(in InventoryEntry entry)
    {
        string? owner = entry.TargetOwnerId ?? InventorySync.Account ?? Client?.AccountUserId;
        if (string.IsNullOrEmpty(owner))
            return null;
        bool folder = entry.Link != null ? entry.Link.TargetKind == "folder" : entry.IsFolder;
        return $"{LinkPrefix}{owner}/{(folder ? "folder" : "item")}/{entry.TargetId}";
    }

    public static bool TryReadLink(string? text, out string ownerId, out string kind, out string id)
    {
        ownerId = kind = id = string.Empty;
        var match = LinkPattern.Match(text?.Trim() ?? string.Empty);
        if (!match.Success)
            return false;
        ownerId = match.Groups[1].Value;
        kind = match.Groups[2].Value;
        id = match.Groups[3].Value;
        return true;
    }

    // saves a pasted link into one of this account's own folders
    public static async Task<InventoryResult> AddLinkAsync(string text, string folderId)
    {
        if (!TryReadLink(text, out var owner, out var kind, out var id))
            return InventoryResult.Failure(InventoryLocale.NotALink(LinkPrefix).Resolve());
        var client = Client;
        if (client == null || !client.IsAuthenticated)
            return NotSignedIn();
        if (owner == InventorySync.Account)
            return InventoryResult.Failure(InventoryLocale.LinkYours.Resolve());
        var result = await client.AddInventoryLink(owner, kind, id, folderId).ConfigureAwait(false);
        if (result.Success)
        {
            InventorySync.Touch();
            return InventoryResult.Success((kind == "folder" ? InventoryLocale.SharedFolderAdded : InventoryLocale.SharedItemAdded).Resolve());
        }
        if (result.Error == AccountEmail.NotVerifiedCode)
        {
            AccountEmail.Refused(saves: true, joins: false);
            return new InventoryResult(false, AccountEmailLocale.SaveRefused.Resolve()) { Code = AccountEmail.NotVerifiedCode };
        }
        return InventoryResult.Failure(result.Status switch
        {
            HttpStatusCode.Forbidden => InventoryLocale.NotShared.Resolve(),
            HttpStatusCode.NotFound => (result.Error == "folder" ? InventoryLocale.FolderGone : InventoryLocale.NothingAtLink).Resolve(),
            HttpStatusCode.Conflict => InventoryLocale.LinkAlready.Resolve(),
            _ => result.Message ?? InventoryLocale.LinkFailed.Resolve(),
        });
    }

    public static event Action<InventoryOpenRequest>? OpenRequested;

    public static void RequestOpen(InventoryOpenRequest request) => OpenRequested?.Invoke(request);

    public static async Task<(InventoryEntry? entry, string? problem)> SharedItemAsync(string ownerId, string itemId)
    {
        var client = Client;
        if (client == null || !client.IsAuthenticated)
            return (null, InventoryLocale.SignInShared.Resolve());
        var read = await client.GetInventoryItem(ownerId, itemId).ConfigureAwait(false);
        if (read.Success && read.Data != null)
            return (EntryOf(read.Data, ownerId == InventorySync.Account ? null : ownerId), null);
        return (null, read.Status == HttpStatusCode.Forbidden || read.Status == HttpStatusCode.NotFound
            ? InventoryLocale.NotShared.Resolve()
            : read.Message ?? InventoryLocale.Unreachable.Resolve());
    }

    public static async Task<string?> SharedFolderProblemAsync(string ownerId, string folderId)
    {
        var client = Client;
        if (client == null || !client.IsAuthenticated)
            return InventoryLocale.SignInShared.Resolve();
        var listed = await client.GetFolderContents(folderId, ownerId == InventorySync.Account ? null : ownerId).ConfigureAwait(false);
        if (listed.Success)
            return null;
        return listed.Status == HttpStatusCode.Forbidden || listed.Status == HttpStatusCode.NotFound
            ? InventoryLocale.NotShared.Resolve()
            : listed.Message ?? InventoryLocale.Unreachable.Resolve();
    }

    private static string? ShareOwner(in InventoryEntry entry) => entry.OwnerId ?? InventorySync.Account ?? Client?.AccountUserId;

    // who can reach this folder or item, for an account allowed to share it
    public static async Task<ApiResponse<InventoryShareListing>> SharesAsync(InventoryEntry entry)
    {
        var client = Client;
        var owner = ShareOwner(entry);
        if (client == null || !client.IsAuthenticated || owner == null)
            return ApiResponse<InventoryShareListing>.Fail(HttpStatusCode.Unauthorized, NotSignedIn().Message);
        return await client.GetInventoryShares(owner, entry.Id).ConfigureAwait(false);
    }

    public static async Task<ApiResponse<InventoryShareListing>> ShareAsync(InventoryEntry entry, string kind, string? granteeId, string access)
    {
        var client = Client;
        var owner = ShareOwner(entry);
        if (client == null || !client.IsAuthenticated || owner == null)
            return ApiResponse<InventoryShareListing>.Fail(HttpStatusCode.Unauthorized, NotSignedIn().Message);
        var answer = await client.SetInventoryShare(owner, entry.Id, kind, granteeId, access).ConfigureAwait(false);
        InventorySync.Touch();
        return answer;
    }

    // revokes one grant, or every grant when kind is null
    public static async Task<ApiResponse<InventoryShareListing>> UnshareAsync(InventoryEntry entry, string? kind, string? granteeId)
    {
        var client = Client;
        var owner = ShareOwner(entry);
        if (client == null || !client.IsAuthenticated || owner == null)
            return ApiResponse<InventoryShareListing>.Fail(HttpStatusCode.Unauthorized, NotSignedIn().Message);
        var answer = await client.RemoveInventoryShare(owner, entry.Id, kind, granteeId).ConfigureAwait(false);
        InventorySync.Touch();
        return answer;
    }

    // refusal text the share page shows as is
    public static string ShareProblem(ApiResponse answer) => answer.Error switch
    {
        "slow-down" => InventoryLocale.TooManyShares.Resolve(),
        "not-friend" => InventoryLocale.FriendsOnly.Resolve(),
        "not-member" => InventoryLocale.GroupsOnly.Resolve(),
        "forbidden" or "read-only" => InventoryLocale.OwnerOnly.Resolve(),
        _ => string.IsNullOrWhiteSpace(answer.Message) ? InventoryLocale.DidNotGoThrough.Resolve() : answer.Message!,
    };

    // CONSENT: a share to this account or a group of its waits until it says yes - xlinka

    public const string SharedFolderPrefix = "shared-with-me-";

    // the one folder accepted shares land in, the service makes it on the first yes and again after a delete
    public static string? SharedFolderId => InventorySync.Account is { Length: > 0 } account ? SharedFolderPrefix + account : null;

    public static bool IsSharedFolder(in InventoryEntry entry)
        => entry.IsFolder && !entry.IsLink && string.IsNullOrEmpty(entry.OwnerId) && entry.Id == SharedFolderId;

    public static async Task<InventoryResult> AcceptShareAsync(InventoryShareRequest request)
    {
        var client = Client;
        if (client == null || !client.IsAuthenticated)
            return NotSignedIn();
        var answer = await client.AcceptInventoryShare(request.Id, InventoryLocale.SharedFolderName.Resolve()).ConfigureAwait(false);
        ShareInbox.Refresh();
        if (answer.Success)
        {
            InventorySync.Touch();
            return InventoryResult.Success(InventoryLocale.ShareAccepted(request.Name).Resolve());
        }
        if (answer.Error == AccountEmail.NotVerifiedCode)
        {
            AccountEmail.Refused(saves: true, joins: false);
            return new InventoryResult(false, AccountEmailLocale.SaveRefused.Resolve()) { Code = AccountEmail.NotVerifiedCode };
        }
        return InventoryResult.Failure(answer.Status == HttpStatusCode.NotFound ? InventoryLocale.ShareGone.Resolve() : answer.Message ?? InventoryLocale.DidNotGoThrough.Resolve());
    }

    public static async Task<InventoryResult> DeclineShareAsync(InventoryShareRequest request)
    {
        var client = Client;
        if (client == null || !client.IsAuthenticated)
            return NotSignedIn();
        var answer = await client.DeclineInventoryShare(request.Id).ConfigureAwait(false);
        ShareInbox.Refresh();
        if (answer.Success || answer.Status == HttpStatusCode.NotFound)
            return InventoryResult.Success(InventoryLocale.ShareDeclined(request.Name).Resolve());
        return InventoryResult.Failure(answer.Message ?? InventoryLocale.DidNotGoThrough.Resolve());
    }

    // their waiting shares become a no and nothing new from them reaches this account
    public static async Task<InventoryResult> BlockSharerAsync(string userId, string name)
    {
        var client = Client;
        if (client == null || !client.IsAuthenticated)
            return NotSignedIn();
        var answer = await client.BlockSharer(userId).ConfigureAwait(false);
        ShareInbox.Refresh();
        return answer.Success
            ? InventoryResult.Success(InventoryLocale.SharerBlocked(name).Resolve())
            : InventoryResult.Failure(answer.Message ?? InventoryLocale.DidNotGoThrough.Resolve());
    }

    public static async Task<InventoryResult> UnblockSharerAsync(string userId, string name)
    {
        var client = Client;
        if (client == null || !client.IsAuthenticated)
            return NotSignedIn();
        var answer = await client.UnblockSharer(userId).ConfigureAwait(false);
        ShareInbox.Refresh();
        return answer.Success || answer.Status == HttpStatusCode.NotFound
            ? InventoryResult.Success(InventoryLocale.SharerUnblocked(name).Resolve())
            : InventoryResult.Failure(answer.Message ?? InventoryLocale.DidNotGoThrough.Resolve());
    }
}
