// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using Lumora.Core.Math;
using Lumora.Nexus.Cloud.Cdn;

namespace Lumora.Core;

public enum InventoryEntryKind
{
    Folder,
    Item,
    World,
}

public readonly struct InventoryEntry
{
    public readonly string Id;
    public readonly string Name;
    public readonly InventoryEntryKind Kind;
    public readonly DateTime ModifiedUtc;
    public readonly long SizeBytes;
    public readonly int ChildCount;
    // "Avatar" or "Object" for an item, the saved mode for a world. empty when the service never stamped it
    public readonly string ItemKind;
    public readonly string Hash;
    public readonly string? ThumbnailHash;
    // "root" at the top. search rows also carry a readable Path
    public readonly string FolderId;
    public readonly string? Path;

    public InventoryEntry(string id, string name, InventoryEntryKind kind, DateTime modifiedUtc, long sizeBytes,
        int childCount, string itemKind, string hash, string? thumbnailHash, string folderId, string? path)
    {
        Id = id;
        Name = name;
        Kind = kind;
        ModifiedUtc = modifiedUtc;
        SizeBytes = sizeBytes;
        ChildCount = childCount;
        ItemKind = itemKind ?? string.Empty;
        Hash = hash ?? string.Empty;
        ThumbnailHash = thumbnailHash;
        FolderId = string.IsNullOrEmpty(folderId) ? Inventory.Root : folderId;
        Path = path;
    }

    // null = the signed-in account's own inventory, else a group id or the sharing account
    public string? OwnerId { get; init; }
    // Id is the link's or share's, target is Link.OwnerId/TargetId
    public InventoryLinkInfo? Link { get; init; }
    public int ShareCount { get; init; }
    public bool IsPublic { get; init; }
    // set when the saver isn't the inventory owner
    public string? SavedByName { get; init; }
    public InventoryDeleteMark? DeleteRequest { get; init; }
    public IReadOnlyList<string>? MissingParts { get; init; }
    // service version of the item, 0 when unknown or not on the service yet. a save over it names this one
    public long Version { get; init; }
    // a group's item or world this account's role there may not spawn or open, sent without its file
    public bool Locked { get; init; }
    // a Market-folder copy names its listing. the service keeps it as it came, a changed one saves as a new item
    public string? MarketListing { get; init; }
    // the root is marked 18+, not just a part
    public bool Mature { get; init; }

    public bool IsBroken => MissingParts is { Count: > 0 };
    public bool IsFolder => Kind == InventoryEntryKind.Folder;
    public bool IsAvatar => Kind == InventoryEntryKind.Item && string.Equals(ItemKind, Inventory.AvatarKind, StringComparison.OrdinalIgnoreCase);
    public bool IsImage => Kind == InventoryEntryKind.Item && string.Equals(ItemKind, Inventory.ImageKind, StringComparison.OrdinalIgnoreCase);
    public bool IsLink => Link != null;
    public bool IsShared => ShareCount > 0 || IsPublic;
    // a link this account keeps, not something shared straight to it or its group
    public bool IsKeptLink => Link?.Via == "link";
    public bool IsLibrary => Link?.Via == Inventory.ShareLibrary;
    public InventoryAccess LinkAccess => Link == null ? InventoryAccess.Owner : InventoryAccessNames.Parse(Link.Access);
    // the link's target, or the row itself
    public string TargetId => Link?.TargetId ?? Id;
    public string? TargetOwnerId => Link?.OwnerId ?? OwnerId;
}

public readonly struct InventoryResult
{
    public readonly bool Ok;
    public readonly string Message;
    // item a save made or overwrote, null otherwise
    public readonly string? ItemId;
    // service code for a refusal the caller can act on like Inventory.NameTakenCode, null otherwise
    public string? Code { get; init; }
    public InventoryResult(bool ok, string message, string? itemId = null) { Ok = ok; Message = message; ItemId = itemId; Code = null; }
    public static InventoryResult Success(string message, string? itemId = null) => new(true, message, itemId);
    public static InventoryResult Failure(string message) => new(false, message);
}

public sealed class InventoryListing
{
    public readonly List<InventoryEntry> Entries = new();
    public string? Problem;
    // the account's access in the listed folder, CanShare = may share what's in it
    public InventoryAccess Access = InventoryAccess.Owner;
    public bool CanShare = true;
    // a group's inventory only, false when this account's role asks before deleting. null when the service did not say
    public bool? CanDelete;
}

public static partial class Inventory
{
    public const string Root = LumoraClient.InventoryRoot;
    public const string AvatarKind = "Avatar";
    public const string ImageKind = "Image";
    public const string ObjectKind = "Object";
    public const string WorldKind = "World";
    internal const string ItemExtension = ".litem";
    internal const string WorldExtension = ".lworld";
    private const int ThumbnailWidth = 256;
    private const int ThumbnailHeight = 144;

    // hash -> local file path of a blob already downloaded this run
    private static readonly ConcurrentDictionary<string, string> Cached = new(StringComparer.OrdinalIgnoreCase);

    public static LumoraClient? Client => Engine.Current?.CDNClient;
    public static bool IsSignedIn => InventorySync.SignedIn;

    internal static InventoryResult NotSignedIn() => InventoryResult.Failure(InventoryLocale.NotSignedIn.Resolve());

    // LISTING

    public static Task<InventoryListing> ListAsync(string folderId) => ListAsync(folderId, null);

    // any inventory the account can reach, its own with ownerId null, a groups, or one shared with it
    public static async Task<InventoryListing> ListAsync(string folderId, string? ownerId)
    {
        var listing = new InventoryListing();
        var service = InventorySync.Service;
        if (service == null || !service.SignedIn)
        {
            listing.Problem = NotSignedIn().Message;
            return listing;
        }
        var result = await service.ListAsync(folderId, ownerId).ConfigureAwait(false);
        if (result.Failed || result.Data == null)
            listing.Problem = result.Message ?? InventoryLocale.NoAnswer.Resolve();
        else
            Fill(listing, result.Data, ownerId);
        InventorySync.MergeInto(listing, folderId, ownerId);
        return listing;
    }

    public static Task<InventoryListing> SearchAsync(string query) => SearchAsync(query, null);

    public static async Task<InventoryListing> SearchAsync(string query, string? ownerId)
    {
        var listing = new InventoryListing();
        var service = InventorySync.Service;
        if (service == null || !service.SignedIn)
        {
            listing.Problem = NotSignedIn().Message;
            return listing;
        }
        var result = await service.SearchAsync(query, ownerId).ConfigureAwait(false);
        if (result.Failed || result.Data == null)
            listing.Problem = result.Message ?? InventoryLocale.NoAnswer.Resolve();
        else
            Fill(listing, result.Data, ownerId);
        InventorySync.MergeSearch(listing, query, ownerId);
        return listing;
    }

    private static void Fill(InventoryListing listing, FolderContents contents, string? ownerId)
    {
        listing.Access = InventoryAccessNames.Parse(contents.Access);
        listing.CanShare = contents.CanShare || listing.Access == InventoryAccess.Owner;
        listing.CanDelete = contents.CanDelete;
        foreach (var folder in contents.Folders)
        {
            listing.Entries.Add(new InventoryEntry(folder.Id, folder.Name, InventoryEntryKind.Folder, folder.CreatedAt,
                0, folder.ItemCount + folder.FolderCount, string.Empty, string.Empty, null, folder.ParentId ?? Root, folder.Path)
            {
                OwnerId = ownerId,
                Link = folder.Link,
                ShareCount = folder.ShareCount,
                IsPublic = folder.IsPublic,
                DeleteRequest = folder.DeleteRequest,
            });
        }
        foreach (var item in contents.Items)
        {
            bool world = string.Equals(item.Kind, WorldKind, StringComparison.OrdinalIgnoreCase);
            string itemKind = world ? (item.WorldMode ?? string.Empty) : item.Kind;
            long size = item.TotalBytes > 0 ? item.TotalBytes : item.FileBytes;
            var missing = MissingOf(item.MissingParts);
            listing.Entries.Add(new InventoryEntry(item.Id, item.Name, world ? InventoryEntryKind.World : InventoryEntryKind.Item,
                item.UpdatedAt, size, 0, itemKind, item.FileHash, item.ThumbnailHash, item.FolderId ?? Root, item.Path)
            {
                OwnerId = ownerId,
                Link = item.Link,
                ShareCount = item.ShareCount,
                IsPublic = item.IsPublic,
                SavedByName = item.SavedByName,
                DeleteRequest = item.DeleteRequest,
                MissingParts = missing,
                Version = item.Version,
                Locked = item.Locked,
                MarketListing = item.MarketListing,
                Mature = item.Mature,
            });
            // the accounts own item, whatever parts this machine still has get re-uploaded
            if (missing != null && string.IsNullOrEmpty(ownerId) && item.Link == null)
                InventorySync.Repair(missing);
        }
    }

    internal static IReadOnlyList<string>? MissingOf(List<string>? parts)
    {
        if (parts == null || parts.Count == 0)
            return null;
        var kept = new List<string>(parts.Count);
        foreach (var part in parts)
        {
            var hash = part?.Trim().ToLowerInvariant();
            if (hash == null || hash.Length != 64 || !IsHex(hash) || kept.Contains(hash) || Assets.BuiltinAssetRegistry.ResUriFor(hash) != null)
                continue;
            kept.Add(hash);
        }
        return kept.Count == 0 ? null : kept;
    }

    private static bool IsHex(string text)
    {
        foreach (var c in text)
        {
            if (!((c >= '0' && c <= '9') || (c >= 'a' && c <= 'f')))
                return false;
        }
        return true;
    }

    internal static InventoryEntry EntryOf(InventoryItemInfo item, string? ownerId)
    {
        bool world = string.Equals(item.Kind, WorldKind, StringComparison.OrdinalIgnoreCase);
        long size = item.TotalBytes > 0 ? item.TotalBytes : item.FileBytes;
        return new InventoryEntry(item.Id, item.Name, world ? InventoryEntryKind.World : InventoryEntryKind.Item, item.UpdatedAt, size, 0,
            world ? (item.WorldMode ?? string.Empty) : item.Kind, item.FileHash, item.ThumbnailHash, item.FolderId ?? Root, item.Path)
        {
            OwnerId = ownerId,
            SavedByName = item.SavedByName,
            MissingParts = MissingOf(item.MissingParts),
            Version = item.Version,
            Locked = item.Locked,
            MarketListing = item.MarketListing,
            Mature = item.Mature,
        };
    }

    // FOLDERS AND MOVES

    // service refusal when a sibling folder already has the name, any case
    public const string NameTakenCode = "name-taken";

    // id made here so a response arriving too late cant create the folder twice
    public static Task<InventoryResult> CreateFolderAsync(string parentId, string name) => CreateFolderAsync(parentId, name, null);

    public static async Task<InventoryResult> CreateFolderAsync(string parentId, string name, string? ownerId)
    {
        if (!ValidName(name, out var error))
            return InventoryResult.Failure(error!);
        name = CleanName(name);
        var client = Client;
        if (client == null || !client.IsAuthenticated)
            return NotSignedIn();
        var result = await client.UpsertFolder(Guid.NewGuid().ToString(), name, parentId, ownerId).ConfigureAwait(false);
        if (result.Error == NameTakenCode)
            return NameTaken(InventoryFolderLocale.NameTakenHere(RefusalField(result, "name") ?? name).Resolve());
        if (result.Error == AccountEmail.NotVerifiedCode)
        {
            AccountEmail.Refused(saves: true, joins: false);
            return new InventoryResult(false, AccountEmailLocale.SaveRefused.Resolve()) { Code = AccountEmail.NotVerifiedCode };
        }
        return result.Success
            ? InventoryResult.Success(InventoryLocale.FolderHere(name).Resolve())
            : InventoryResult.Failure(result.Message ?? InventoryLocale.FolderFailed.Resolve());
    }

    private static InventoryResult NameTaken(string message) => new(false, message) { Code = NameTakenCode };

    // one field of the services refusal like the blocking folders name, null when it sent none
    private static string? RefusalField(Lumora.Nexus.Cloud.Cdn.ApiResponse refusal, string key)
    {
        if (string.IsNullOrEmpty(refusal.RawBody))
            return null;
        try
        {
            using var body = System.Text.Json.JsonDocument.Parse(refusal.RawBody);
            return body.RootElement.ValueKind == System.Text.Json.JsonValueKind.Object && body.RootElement.TryGetProperty(key, out var value)
                && value.ValueKind == System.Text.Json.JsonValueKind.String ? value.GetString() : null;
        }
        catch (System.Text.Json.JsonException)
        {
            return null;
        }
    }

    // a save not uploaded yet is renamed here, everything else on the service
    // a kept link renames the link, something shared straight to the account only its sharer can rename
    public static async Task<InventoryResult> RenameAsync(InventoryEntry entry, string name)
    {
        if (!ValidName(name, out var error))
            return InventoryResult.Failure(error!);
        name = CleanName(name);
        if (!IsSignedIn)
            return NotSignedIn();
        if (entry.IsLibrary)
            return InventoryResult.Failure(InventoryLibraryLocale.Stays.Resolve());
        if (entry.IsLink && !entry.IsKeptLink)
            return InventoryResult.Failure(InventoryLocale.RenameShared(entry.Name, OwnerLabel(entry)).Resolve());
        if (!entry.IsFolder && !entry.IsLink && await InventorySync.RenameAsync(entry.Id, name).ConfigureAwait(false) is { } renamed)
            return renamed;
        var client = Client;
        if (client == null || !client.IsAuthenticated)
            return NotSignedIn();
        var result = entry.IsLink
            ? await client.UpdateInventoryLink(entry.Id, name, null).ConfigureAwait(false)
            : entry.IsFolder
                ? await client.RenameFolder(entry.Id, name, entry.OwnerId).ConfigureAwait(false)
                : await client.RenameInventoryItem(entry.Id, name, entry.OwnerId).ConfigureAwait(false);
        if (entry.IsFolder && result.Error == NameTakenCode)
            return NameTaken(InventoryFolderLocale.NameTakenHere(RefusalField(result, "name") ?? name).Resolve());
        return result.Success
            ? InventoryResult.Success(InventoryLocale.Renamed(name).Resolve())
            : InventoryResult.Failure(result.Message ?? InventoryLocale.RenameFailed.Resolve());
    }

    // within one inventory only, a group's save stays the group's. copy it to take it elsewhere
    public static Task<InventoryResult> MoveAsync(InventoryEntry entry, string targetFolderId, string targetName)
        => MoveAsync(entry, targetFolderId, targetName, entry.OwnerId);

    public static async Task<InventoryResult> MoveAsync(InventoryEntry entry, string targetFolderId, string targetName, string? targetOwnerId)
    {
        if (!IsSignedIn)
            return NotSignedIn();
        if (entry.IsLibrary)
            return InventoryResult.Failure(InventoryLibraryLocale.Stays.Resolve());
        if (!SameOwner(entry.OwnerId, targetOwnerId))
            return InventoryResult.Failure(InventoryLocale.MoveInside(entry.Name).Resolve());
        if (entry.IsLink && !entry.IsKeptLink)
            return InventoryResult.Failure(InventoryLocale.SharedStaysTop(entry.Name).Resolve());
        if (string.Equals(entry.FolderId, targetFolderId, StringComparison.Ordinal))
            return InventoryResult.Success(InventoryLocale.AlreadyThere.Resolve());
        if (entry.IsFolder && string.Equals(entry.Id, targetFolderId, StringComparison.Ordinal))
            return InventoryResult.Failure(InventoryLocale.NotInsideItself.Resolve());
        if (!entry.IsFolder && !entry.IsLink && await InventorySync.MoveAsync(entry.Id, targetFolderId, targetName).ConfigureAwait(false) is { } moved)
            return moved;
        var client = Client;
        if (client == null || !client.IsAuthenticated)
            return NotSignedIn();
        var result = entry.IsLink
            ? await client.UpdateInventoryLink(entry.Id, null, targetFolderId).ConfigureAwait(false)
            : entry.IsFolder
                ? await client.MoveFolder(entry.Id, targetFolderId, entry.OwnerId).ConfigureAwait(false)
                : await client.MoveItemToFolder(entry.Id, targetFolderId, entry.OwnerId).ConfigureAwait(false);
        // the screen offers a merge instead
        if (entry.IsFolder && result.Error == NameTakenCode)
            return NameTaken(InventoryFolderLocale.NameTakenThere(RefusalField(result, "name") ?? entry.Name, targetName).Resolve());
        return result.Success
            ? InventoryResult.Success(InventoryLocale.Moved(entry.Name, targetName).Resolve())
            : InventoryResult.Failure(result.Message ?? InventoryLocale.MoveFailed.Resolve());
    }

    // moves the folder into the target, merging into a same-name folder there if one exists, else a plain move
    // pending local saves headed for the moved folder follow it -xlinka
    public static async Task<InventoryResult> MergeAsync(InventoryEntry entry, string targetFolderId, string targetName)
    {
        if (!IsSignedIn)
            return NotSignedIn();
        if (!entry.IsFolder || entry.IsLink)
            return InventoryResult.Failure(InventoryFolderLocale.MergeFailed.Resolve());
        var client = Client;
        if (client == null || !client.IsAuthenticated)
            return NotSignedIn();
        var result = await client.MergeFolder(entry.Id, targetFolderId, entry.OwnerId).ConfigureAwait(false);
        if (result.Failed)
        {
            string held = RefusalField(result, "name") ?? entry.Name;
            return InventoryResult.Failure(result.Error switch
            {
                "shared" => InventoryFolderLocale.MergeShared(held).Resolve(),
                "delete-requested" => InventoryFolderLocale.MergeAsked(held).Resolve(),
                _ => result.Message ?? InventoryFolderLocale.MergeFailed.Resolve(),
            });
        }
        var folded = result.Data?.Folded;
        if (folded != null)
        {
            foreach (var fold in folded)
                await InventorySync.RefolderAsync(fold.From, fold.Into).ConfigureAwait(false);
        }
        return folded is { Count: > 0 }
            ? InventoryResult.Success(InventoryFolderLocale.Merged(entry.Name, targetName).Resolve())
            : InventoryResult.Success(InventoryLocale.Moved(entry.Name, targetName).Resolve());
    }

    // a kept link is removed, the linked folder stays, and taking out what came from a share is this account's no
    // to it. a row a share put straight in, which older services list, is declined the same way
    public static async Task<InventoryResult> DeleteAsync(InventoryEntry entry)
    {
        if (!IsSignedIn)
            return NotSignedIn();
        var client = Client;
        if (entry.IsLink)
        {
            if (client == null || !client.IsAuthenticated)
                return NotSignedIn();
            if (entry.IsLibrary)
                return InventoryResult.Failure(InventoryLibraryLocale.Stays.Resolve());
            var gone = entry.IsKeptLink
                ? await client.DeleteInventoryLink(entry.Id).ConfigureAwait(false)
                : await client.DeclineInventoryShare(entry.Id).ConfigureAwait(false);
            return gone.Success
                ? InventoryResult.Success(InventoryLocale.TakenOut(entry.Name, OwnerLabel(entry)).Resolve())
                : InventoryResult.Failure(gone.Message ?? InventoryLocale.TakeOutFailed.Resolve());
        }
        if (!entry.IsFolder && await InventorySync.DeleteAsync(entry.Id).ConfigureAwait(false) is { } deleted)
            return deleted;
        if (client == null || !client.IsAuthenticated)
            return NotSignedIn();
        var result = entry.IsFolder
            ? await client.DeleteFolder(entry.Id, entry.OwnerId).ConfigureAwait(false)
            : await client.DeleteInventoryItem(entry.Id, entry.OwnerId).ConfigureAwait(false);
        if (result.Error == "needs-approval")
            return await RequestDeleteAsync(entry).ConfigureAwait(false);
        if (result.Failed)
            return InventoryResult.Failure(result.Message ?? InventoryLocale.DeleteFailed.Resolve());
        if (entry.IsFolder)
            await InventorySync.DropFolderAsync(entry.Id).ConfigureAwait(false);
        InventorySync.SpaceFreed();
        return InventoryResult.Success(InventoryLocale.Deleted(entry.Name).Resolve());
    }

    private static bool SameOwner(string? a, string? b)
        => string.IsNullOrEmpty(a) ? string.IsNullOrEmpty(b) || b == InventorySync.Account : string.Equals(a, b, StringComparison.Ordinal);

    // owner name of a shared row for a line of text, "bo" or "Lantern Village"
    public static string OwnerLabel(in InventoryEntry entry)
        => entry.Link is { OwnerName.Length: > 0 } link ? link.OwnerName : InventoryLocale.ItsOwner.Resolve();

    // SAVING

    // serialises on the calling (world) thread, stores locally off it, then sync takes over.
    // permission check here as well as in the UI so a later route can't skip it -xlinka
    public static Task<InventoryResult> SaveItemAsync(Slot slot, string? name, string? folderId)
        => SaveItemAsync(slot, name, OwnFolder(folderId), null);

    public static Task<InventoryResult> SaveItemAsync(Slot slot, string? name, string? folderId, byte[]? picture)
        => SaveItemAsync(slot, name, OwnFolder(folderId), picture);

    // over = the id of a saved item this replaces, it keeps its own name and folder
    public static Task<InventoryResult> SaveItemAsync(Slot slot, string? name, InventoryPlace place, byte[]? picture = null, string? over = null)
    {
        if (slot == null || slot.IsDestroyed || slot.World == null)
            return Task.FromResult(InventoryResult.Failure(InventoryLocale.NothingToSave.Resolve()));
        if (!MaySave(slot, null, out var refusal))
        {
            Logging.Logger.Log($"Inventory: '{slot.Name.Value}' refused here: {refusal}");
            return Task.FromResult(InventoryResult.Failure(refusal ?? InventoryLocale.CannotSave.Resolve()));
        }
        if (!IsSignedIn)
            return Task.FromResult(NotSignedIn());

        string label = CleanName(name, CleanName(slot.Name));
        string kind = ItemKindOf(slot);
        Persistence.DataTreeDictionary tree;
        try
        {
            tree = PackItem(slot);
        }
        catch (UnauthorizedAccessException refused)
        {
            Logging.Logger.Log($"Inventory: '{slot.Name.Value}' refused here: {refused.Message}");
            return Task.FromResult(InventoryResult.Failure(refused.Message));
        }
        catch (Exception ex)
        {
            return Task.FromResult(InventoryResult.Failure(InventoryLocale.PackFailed(label, ex.Message).Resolve()));
        }
        var image = picture == null && kind == ImageKind ? PictureOf(slot)?.URL.Value : null;
        return SavePicturedAsync(slot, tree, label, kind, place, picture, image, over);
    }

    // the item as the inventory keeps it, with where it sat noted so it comes back the same size. world update thread
    internal static Persistence.DataTreeDictionary PackItem(Slot slot)
    {
        Scripting.ScriptLifecycle.Saving(slot.World, slot);
        var tree = slot.SaveObject(Persistence.DependencyHandling.CollectAssets).Root;
        NotePlacement(tree, slot);
        return tree;
    }

    // a grab parents the object under the holders hand and the save-copy gate counts the hands owner as the objects
    // owner
    // on its own that lets a guest save another users marked item just by holding it, so the copy-leaving-the-world
    // rule runs first -xlinka
    public static bool MaySave(Slot slot, User? actor, out string? refusal)
    {
        if (!Components.Files.CarriedFile.MayTake(slot, actor, out refusal, out _))
            return false;
        if (Components.ItemProtection.AllowsSaveCopy(slot, actor, out var reason))
            return true;
        refusal = reason == null || reason.StartsWith("role ", StringComparison.Ordinal) ? RefusedByRole.Resolve()
            : reason.StartsWith("this object is marked", StringComparison.Ordinal) ? Components.Files.CarriedFile.RefusedByMarker.Resolve()
            : reason;
        return false;
    }

    public static readonly Localization.LocaleText RefusedByRole = Localization.LocaleTextExtensions.AsLocale("Inventory.Refused.Role", "Your role in this world can't save copies of other people's things.");

    private static InventoryPlace OwnFolder(string? folderId) => new(null, string.IsNullOrEmpty(folderId) ? Root : folderId!, string.Empty);

    // never the handed image, files are by content so dropping the cards copy after upload deletes the photo
    // from the world it stands in. nasty -xlinka
    private static async Task<InventoryResult> SavePicturedAsync(Slot slot, Persistence.DataTreeDictionary tree, string label,
        string kind, InventoryPlace place, byte[]? picture, Uri? image, string? over)
    {
        byte[]? card = null;
        // decoded off the world thread, a large picture is a long decode
        if (picture != null)
            card = await Task.Run(() => Photos.ItemThumbnail.FromImage(picture)).ConfigureAwait(false);
        else if (image != null && image.Scheme == "local" && Engine.Current?.LocalDB is { } db)
        {
            card = await Task.Run(async () => await db.ReadAssetBytesAsync(image.ToString()).ConfigureAwait(false) is { } file
                ? Photos.ItemThumbnail.FromImage(file)
                : null).ConfigureAwait(false);
        }
        card ??= await Photos.ItemThumbnail.CaptureAsync(slot).ConfigureAwait(false);
        return await InventorySync.SaveAsync(tree, ItemExtension, label, kind, place, card, null, over).ConfigureAwait(false);
    }

    public static async Task<string?> TopFolderAsync(string name)
    {
        for (int attempt = 0; attempt < 2; attempt++)
        {
            var listing = await ListAsync(Root).ConfigureAwait(false);
            foreach (var entry in listing.Entries)
            {
                if (entry.IsFolder && !entry.IsLink && string.Equals(entry.Name, name, StringComparison.OrdinalIgnoreCase))
                    return entry.Id;
            }
            if (attempt == 0 && await CreateFolderAsync(Root, name).ConfigureAwait(false) is { Ok: false } made && made.Code != NameTakenCode)
                return null;
        }
        return null;
    }

    public static Task<InventoryResult> SaveWorldAsync(World world, string? name, string? folderId, string? itemId = null)
        => SaveWorldAsync(world, name, OwnFolder(folderId), itemId);

    public static Task<InventoryResult> SaveWorldAsync(World world, string? name, InventoryPlace place, string? itemId = null)
    {
        if (world == null || world.IsDestroyed)
            return Task.FromResult(InventoryResult.Failure(InventoryLocale.NoWorldToSave.Resolve()));
        if (world.IsSessionStartPending)
            return Task.FromResult(InventoryResult.Failure(InventoryLocale.WorldLoading.Resolve()));
        if (!IsSignedIn)
            return Task.FromResult(NotSignedIn());
        // writing over its own item is the host's, any other save is a copy - xlinka
        bool over = itemId != null;
        if (over ? !WorldSaveRights.MaySaveOver(world) : !WorldSaveRights.MayCopy(world))
            return Task.FromResult(InventoryResult.Failure((over ? InventoryLocale.WorldSaveHostOnly : InventoryLocale.WorldCopyHostOnly).Resolve()));
        if (PublishedWorldCopies.Refuses(world, out var copyRefusal))
            return Task.FromResult(InventoryResult.Failure(copyRefusal ?? string.Empty) with { Code = PublishedWorldCopies.RefusedCode });

        string label = CleanName(name, CleanName(world.Name, WorldKind));
        Persistence.DataTreeDictionary tree;
        try
        {
            tree = world.SaveWorld();
        }
        catch (Exception ex)
        {
            return Task.FromResult(InventoryResult.Failure(InventoryLocale.PackFailed(label, ex.Message).Resolve()));
        }
        // saving over the item this world came from names the version it came from, so a newer save from another
        // machine meanwhile is kept and this one goes in beside it
        long? baseVersion = itemId != null && itemId == world.SavedItemId ? world.SavedItemVersion : null;
        return InventorySync.SaveAsync(tree, WorldExtension, label, WorldKind, place, CardOf(world), world.Mode.ToString(), itemId, baseVersion);
    }

    // the view only pictures the world its on, any other world keeps using its own last picture -xlinka
    private static byte[]? CardOf(World world)
    {
        try
        {
            var input = Engine.Current?.InputInterface;
            if (ReferenceEquals(Engine.Current?.WorldManager?.FocusedWorld, world) && input != null
                && input.TryCaptureWorldView(ThumbnailWidth, ThumbnailHeight, out var jpeg) && jpeg != null && jpeg.Length > 0)
                return jpeg;
            return world.PreviewThumbnailBase64 is { Length: > 0 } kept ? Convert.FromBase64String(kept) : null;
        }
        catch
        {
            return null;
        }
    }

    public static Task<InventoryResult> KeepSentAsync(InventoryEntry sent, string? folderId) => KeepSentAsync(sent, OwnFolder(folderId));

    public static async Task<InventoryResult> KeepSentAsync(InventoryEntry sent, InventoryPlace place)
    {
        if (!IsSignedIn)
            return NotSignedIn();
        var (path, problem) = await FetchToCacheAsync(sent).ConfigureAwait(false);
        if (path == null)
            return InventoryResult.Failure(problem ?? InventoryLocale.FetchFailed(sent.Name).Resolve());
        Persistence.DataTreeDictionary? tree;
        try
        {
            tree = Persistence.DataTreeConverter.LoadFromBytes(Persistence.LocalEncryption.Decrypt(await File.ReadAllBytesAsync(path).ConfigureAwait(false)))
                as Persistence.DataTreeDictionary;
        }
        catch (Exception ex)
        {
            return InventoryResult.Failure(InventoryLocale.ReadFailedWhy(sent.Name, ex.Message).Resolve());
        }
        if (tree == null)
            return InventoryResult.Failure(InventoryLocale.ReadFailed(sent.Name).Resolve());
        // a copy, another accounts sealed item stays that accounts
        var keeper = InventorySync.Account ?? Client?.AccountUserId;
        foreach (var owner in Security.SealTree.OwnersIn(tree))
        {
            if (!string.Equals(owner, keeper, StringComparison.Ordinal))
                return InventoryResult.Failure(Security.ProtectionLocale.By(Security.ItemSeals.NameOf(null, owner)).Resolve());
        }
        var picture = await FetchThumbnailAsync(sent).ConfigureAwait(false);
        bool world = sent.Kind == InventoryEntryKind.World;
        string kind = world ? WorldKind : sent.ItemKind.Length > 0 ? sent.ItemKind : ObjectKind;
        return await InventorySync.SaveAsync(tree, world ? WorldExtension : ItemExtension, CleanName(sent.Name), kind, place, picture,
            world ? WorldModeOrNull(sent.ItemKind) : null).ConfigureAwait(false);
    }

    public static string? WorldModeOrNull(string? mode)
        => Enum.TryParse<WorldMode>(mode, ignoreCase: true, out var parsed) && Enum.IsDefined(parsed)
            && !int.TryParse(mode, out _) ? parsed.ToString() : null;

    // FETCHING

    // the same hash is only fetched once per run
    // progress = share of the files that are here, reported from any thread
    public static async Task<(string? path, string? problem)> FetchToCacheAsync(InventoryEntry entry, IProgress<float>? progress = null)
    {
        // a save not uploaded yet is already on this machine. once uploaded it's the service's under the hash it went
        // up as, the local copy is dropped once nothing needs it
        var hash = entry.Hash;
        if (InventorySync.Find(entry.Id) is { } row)
        {
            if (row.State != InventoryRowState.Synced || string.IsNullOrEmpty(row.CloudHash))
                return await FetchLocalAsync(row).ConfigureAwait(false);
            hash = row.CloudHash!;
        }
        if (string.IsNullOrEmpty(hash))
            return (null, InventoryLocale.NoContent.Resolve());
        if (Cached.TryGetValue(hash, out var have) && File.Exists(have))
            return (have, null);
        var client = Client;
        var db = Engine.Current?.LocalDB;
        if (client == null || !client.IsAuthenticated)
            return (null, NotSignedIn().Message);
        if (db == null)
            return (null, InventoryLocale.CacheNotUp.Resolve());
        var fetched = await client.FetchContent(hash).ConfigureAwait(false);
        if (fetched.Failed || fetched.Data == null)
            return (null, fetched.Message ?? InventoryLocale.DownloadFailed.Resolve());

        // everything the graph names downloads before the graph loads, so providers find every asset in the local
        // database and nothing pops in late or stays blank
        try
        {
            if (Persistence.DataTreeConverter.LoadFromBytes(Persistence.LocalEncryption.Decrypt(fetched.Data)) is Persistence.DataTreeDictionary tree)
            {
                var problems = new List<string>();
                await Persistence.CloudAssetPacker.PrefetchAsync(tree, client, db, problems, progress).ConfigureAwait(false);
                if (problems.Count > 0)
                    Logging.Logger.Warn($"Inventory: \"{entry.Name}\" is missing {problems.Count} asset(s): {string.Join("; ", problems)}");
            }
        }
        catch (Exception ex)
        {
            Logging.Logger.Warn($"Inventory: could not read the asset list of \"{entry.Name}\": {ex.Message}");
        }

        try
        {
            var path = db.GetTempFilePath();
            await File.WriteAllBytesAsync(path, SealedCopy(fetched.Data)).ConfigureAwait(false);
            Cached[hash] = path;
            return (path, null);
        }
        catch (Exception ex)
        {
            return (null, InventoryLocale.KeepDownloadFailed(ex.Message).Resolve());
        }
    }

    private static byte[] SealedCopy(byte[] bytes)
        => Persistence.LocalEncryption.IsEncrypted(bytes) ? bytes : Persistence.LocalEncryption.Encrypt(bytes);

    // read through the database so an encrypted copy comes out plain, into its own file. whatever opens it may write
    // back and the database's file must stay untouched
    private static async Task<(string? path, string? problem)> FetchLocalAsync(InventoryRow row)
    {
        if (Cached.TryGetValue(row.LocalUri, out var have) && File.Exists(have))
            return (have, null);
        var db = Engine.Current?.LocalDB;
        if (db == null)
            return (null, InventoryLocale.CacheNotUp.Resolve());
        var bytes = await db.ReadAssetBytesAsync(row.LocalUri).ConfigureAwait(false);
        if (bytes == null)
            return (null, InventoryLocale.CopyGone(row.Name).Resolve());
        try
        {
            var path = db.GetTempFilePath();
            await File.WriteAllBytesAsync(path, SealedCopy(bytes)).ConfigureAwait(false);
            Cached[row.LocalUri] = path;
            return (path, null);
        }
        catch (Exception ex)
        {
            return (null, InventoryLocale.CopyOpenFailed(ex.Message).Resolve());
        }
    }

    // read locally while this machine has it. once uploaded the copy may be gone and the service has it under the same hash
    public static async Task<byte[]?> FetchThumbnailAsync(InventoryEntry entry)
    {
        if (InventorySync.Find(entry.Id) is { ThumbnailUri: { } picture } && Engine.Current?.LocalDB is { } db
            && await db.ReadAssetBytesAsync(picture).ConfigureAwait(false) is { } kept)
            return kept;
        if (string.IsNullOrEmpty(entry.ThumbnailHash))
            return null;
        var client = Client;
        if (client == null || !client.IsAuthenticated)
            return null;
        var fetched = await client.FetchContent(entry.ThumbnailHash!).ConfigureAwait(false);
        return fetched.Success ? fetched.Data : null;
    }

    public static async Task<string?> ImageHashAsync(InventoryEntry entry)
    {
        if (!entry.IsImage)
            return null;
        byte[]? bytes = null;
        string hash = entry.Hash;
        if (InventorySync.Find(entry.Id) is { } row)
        {
            if (row.State != InventoryRowState.Synced || string.IsNullOrEmpty(row.CloudHash))
                bytes = Engine.Current?.LocalDB is { } db ? await db.ReadAssetBytesAsync(row.LocalUri).ConfigureAwait(false) : null;
            else
                hash = row.CloudHash!;
        }
        if (bytes == null && !string.IsNullOrEmpty(hash))
        {
            if (Cached.TryGetValue(hash, out var kept) && File.Exists(kept))
                bytes = Persistence.LocalEncryption.Decrypt(await File.ReadAllBytesAsync(kept).ConfigureAwait(false));
            else if (Client is { IsAuthenticated: true } client)
            {
                var fetched = await client.FetchContent(hash).ConfigureAwait(false);
                bytes = fetched.Success ? fetched.Data : null;
            }
        }
        if (bytes == null)
            return null;

        Persistence.DataTreeDictionary? tree;
        try
        {
            tree = Persistence.DataTreeConverter.LoadFromBytes(Persistence.LocalEncryption.Decrypt(bytes)) as Persistence.DataTreeDictionary;
        }
        catch (Exception)
        {
            return null;
        }
        if (tree?.TryGetNode("Object") is not Persistence.DataTreeDictionary saved || saved.TryGetList("Components") is not { } components)
            return null;
        foreach (var node in components.Children)
        {
            if (node is Persistence.DataTreeDictionary component
                && component.TryGetNode("Type") is Persistence.DataTreeValue { Value: string type }
                && type == typeof(Assets.ImageProvider).FullName
                && component.TryGetNode("Data") is Persistence.DataTreeDictionary data
                && data.TryGetNode("URL") is Persistence.DataTreeValue { IsUrl: true } url)
                return ContentHashOf(((string)url.Value!).Substring(1));
        }
        return null;
    }

    // a lumora address carries its hash. a local one is this machine's file under the same hash the service uses once uploaded
    private static string? ContentHashOf(string address)
    {
        if (address.StartsWith(Persistence.CloudAssetPacker.CloudScheme + ":", StringComparison.Ordinal))
            return Uri.TryCreate(address, UriKind.Absolute, out var uri) ? Assets.CloudVariants.HashOf(uri) : null;
        if (!address.StartsWith("local://", StringComparison.Ordinal))
            return null;
        var key = address.Substring(address.LastIndexOf('/') + 1);
        return Assets.TextureGpuCache.NamesItsContent(key) && key.IndexOf('.') < 0 ? key.ToLowerInvariant() : null;
    }

    // world update thread only. the fetch happens before, on whatever thread the caller awaited on
    public static Slot? LoadItem(World world, string path, string name)
    {
        if (world?.RootSlot == null || !File.Exists(path))
            return null;
        Slot? slot = null;
        try
        {
            using var own = world.EnterSpawnAllocation();
            slot = world.RootSlot.AddSlot(string.IsNullOrWhiteSpace(name) ? "Item" : name);
            var tree = ReadItem(path) ?? throw new InvalidDataException("File does not contain a saved object graph.");
            slot.LoadObject(tree);
            RestorePlacement(slot, tree, world.LocalUser?.Root);
            return slot;
        }
        catch (Exception ex)
        {
            Logging.Logger.Error($"Inventory: failed to load '{name}': {ex.Message}");
            if (slot != null && !slot.IsDestroyed)
                slot.Destroy();
            return null;
        }
    }

    // read, decrypt and parse on any thread, that part of a big item's spawn needs no world and was a good chunk of
    // the spawn frame
    // null when the file holds no item
    public static Persistence.DataTreeDictionary? ReadItem(string path)
    {
        if (!File.Exists(path))
            return null;
        return Persistence.DataTreeConverter.LoadFromBytes(Persistence.LocalEncryption.Decrypt(File.ReadAllBytes(path)))
            as Persistence.DataTreeDictionary;
    }

    // for a tree from ReadItem. world update thread only
    public static Slot? LoadItem(World world, Persistence.DataTreeDictionary tree, string name)
    {
        if (world?.RootSlot == null)
            return null;
        Slot? slot = null;
        try
        {
            using var own = world.EnterSpawnAllocation();
            slot = world.RootSlot.AddSlot(string.IsNullOrWhiteSpace(name) ? "Item" : name);
            slot.LoadObject(tree);
            RestorePlacement(slot, tree, world.LocalUser?.Root);
            return slot;
        }
        catch (Exception ex)
        {
            Logging.Logger.Error($"Inventory: failed to load '{name}': {ex.Message}");
            // don't leave an empty named slot behind
            if (slot != null && !slot.IsDestroyed)
                slot.Destroy();
            return null;
        }
    }

    // must run on the world's update thread. whenDone gets the whole slot, or null on failure
    public static Slot? LoadItemStaged(World world, Persistence.DataTreeDictionary tree, string name, Action<Slot>? whenStarted, Action<Slot?> whenDone)
    {
        if (world?.RootSlot == null)
            return null;
        Slot? slot = null;
        try
        {
            using (world.EnterSpawnAllocation())
                slot = world.RootSlot.AddSlot(string.IsNullOrWhiteSpace(name) ? "Item" : name);
            var spawned = slot;
            slot.LoadObjectStaged(tree, world.EnterSpawnAllocation, started =>
            {
                RestorePlacement(started, tree, world.LocalUser?.Root);
                whenStarted?.Invoke(started);
            }, loaded =>
            {
                // don't leave half an item in the world
                if (loaded == null && !spawned.IsDestroyed)
                {
                    Logging.Logger.Error($"Inventory: failed to load '{name}'.");
                    spawned.Destroy();
                }
                whenDone(loaded);
            });
            return slot;
        }
        catch (Exception ex)
        {
            Logging.Logger.Error($"Inventory: failed to load '{name}': {ex.Message}");
            if (slot != null && !slot.IsDestroyed)
                slot.Destroy();
            return null;
        }
    }

    // HELPERS

    internal static string ExtensionFor(string kind) => string.Equals(kind, WorldKind, StringComparison.OrdinalIgnoreCase) ? WorldExtension : ItemExtension;

    // keep what just uploaded, a spawn of it would fetch the same bytes
    internal static void Keep(string hash, byte[] packed, bool world)
    {
        try
        {
            var db = Engine.Current?.LocalDB;
            if (db == null)
                return;
            var path = db.GetTempFilePath();
            File.WriteAllBytes(path, SealedCopy(packed));
            Cached[hash] = path;
        }
        catch { }
    }

    public static string NotUploaded(string name, List<string> problems)
    {
        const int Named = 4;
        var named = string.Join("; ", problems.GetRange(0, System.Math.Min(Named, problems.Count)));
        var more = problems.Count > Named ? InventoryLocale.AndMore(problems.Count - Named).Resolve() : string.Empty;
        return (problems.Count == 1
            ? InventoryLocale.SaveFailedOne(name, named)
            : InventoryLocale.SaveFailedMany(name, problems.Count, named, more)).Resolve();
    }

    public static string LeftOut(string name, List<string> dropped)
    {
        const int Named = 4;
        var named = string.Join("; ", dropped.GetRange(0, System.Math.Min(Named, dropped.Count)));
        var more = dropped.Count > Named ? InventoryLocale.AndMore(dropped.Count - Named).Resolve() : string.Empty;
        return (dropped.Count == 1
            ? InventoryLocale.SavedWithoutOne(name, named)
            : InventoryLocale.SavedWithoutMany(name, dropped.Count, named, more)).Resolve();
    }

    public static string ItemKindOf(Slot slot)
        => OwnParts.Component<global::Lumora.Core.Components.Avatar.AvatarForm>(slot) != null ? AvatarKind
            : PictureOf(slot) != null ? ImageKind
            : ObjectKind;

    // picture = one image on a flat quad on the slot itself, like an imported or pasted image. null for anything else
    public static Assets.ImageProvider? PictureOf(Slot slot)
    {
        var image = slot.GetComponent<Assets.ImageProvider>();
        if (image == null)
            return null;
        foreach (var renderer in slot.GetComponents<Components.MeshRenderer>())
        {
            if (renderer.Mesh.Target is Components.Meshes.QuadMesh)
                return image;
        }
        return null;
    }

    // NAMES
    // service files by path and refuses a slash in a name, so markup stripped, control chars to spaces, slashes to dashes -xlinka

    public const int NameLimit = 64;

    private static readonly System.Text.RegularExpressions.Regex StrayCloseTag = new(@"</\s*[A-Za-z][A-Za-z-]*\s*>");

    public static string CleanName(string? name, string fallback = "Item")
    {
        string plain = PlainName(name);
        if (plain.Length > NameLimit)
            plain = plain[..global::Lumora.Core.Input.TextElements.Floor(plain, NameLimit)].TrimEnd();
        return plain.Length > 0 ? plain : fallback;
    }

    private static string PlainName(string? name)
    {
        if (string.IsNullOrEmpty(name))
            return string.Empty;
        string shown = StrayCloseTag.Replace(Helio.UI.RichTextParser.Plain(name), string.Empty);
        var kept = new System.Text.StringBuilder(shown.Length);
        foreach (char c in shown)
            kept.Append(c is '/' or '\\' ? '-' : char.IsControl(c) ? ' ' : c);
        return kept.ToString().Trim();
    }

    // refused only when nothing is left after cleaning or it's over the service's limit. markup and slashes get
    // stripped, not refused
    public static bool ValidName(string? name, out string? error)
    {
        error = null;
        string plain = PlainName(name);
        if (plain.Length == 0)
        {
            error = InventoryLocale.GiveName.Resolve();
            return false;
        }
        if (plain.Length > NameLimit)
        {
            error = InventoryLocale.NameTooLong.Resolve();
            return false;
        }
        return true;
    }

    public static string FormatBytes(long bytes)
    {
        if (bytes >= 1024L * 1024L * 1024L) return $"{bytes / (1024.0 * 1024.0 * 1024.0):0.0} GB";
        if (bytes >= 1024L * 1024L) return $"{bytes / (1024.0 * 1024.0):0.0} MB";
        if (bytes >= 1024L) return $"{bytes / 1024.0:0} KB";
        return $"{bytes} B";
    }
}
