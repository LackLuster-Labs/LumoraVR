// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Net;
using System.Threading.Tasks;
using Lumora.Nexus.Cloud.Cdn;

namespace Lumora.Core.Components.UI;

internal interface IInventorySource
{
    bool SignedIn { get; }
    Task<InventoryListing> List(string folderId);
    Task<InventoryListing> List(InventoryPlace place);
    Task<InventoryListing> Search(string query, string? ownerId = null);
    Task<InventoryResult> CreateFolder(InventoryPlace parent, string name);
    Task<InventoryResult> Rename(InventoryEntry entry, string name);
    Task<InventoryResult> Move(InventoryEntry entry, InventoryPlace target);
    // moves a folder into the same-named folder in target and merges them, offered when a move fails with
    // Inventory.NameTakenCode
    Task<InventoryResult> Merge(InventoryEntry folder, InventoryPlace target);
    Task<InventoryResult> Delete(InventoryEntry entry);
    Task<InventoryResult> SaveItem(Slot slot, string name, InventoryPlace place);
    // replaces the saved item over
    Task<InventoryResult> SaveItemOver(Slot slot, string name, InventoryPlace place, string over) => SaveItem(slot, name, place);
    Task<(string? path, string? problem)> FetchToCache(InventoryEntry entry);
    Task<byte[]?> FetchThumbnail(InventoryEntry entry);
    Task<InventoryResult> KeepSentHere(InventoryEntry sent);
    // upload progress of saves made here, null where nothing syncs
    InventorySyncStatus? SyncStatus { get; }

    // null when unreadable
    Task<List<GroupInfo>?> Groups();
    IReadOnlyList<FriendInfo> Friends { get; }
    Task<ApiResponse<InventoryShareListing>> Shares(InventoryEntry entry);
    Task<ApiResponse<InventoryShareListing>> Share(InventoryEntry entry, string kind, string? granteeId, string access);
    Task<ApiResponse<InventoryShareListing>> Unshare(InventoryEntry entry, string? kind, string? granteeId);
    Task<InventoryResult> AddLink(string text, string folderId);
}

internal sealed class CloudInventorySource : IInventorySource
{
    public bool SignedIn => Inventory.IsSignedIn;
    public InventorySyncStatus? SyncStatus => InventorySync.SignedIn ? InventorySync.Status : null;
    public Task<InventoryListing> List(string folderId) => Inventory.ListAsync(folderId);
    public Task<InventoryListing> List(InventoryPlace place) => Inventory.ListAsync(place.FolderId, place.OwnerId);
    public Task<InventoryListing> Search(string query, string? ownerId = null) => Inventory.SearchAsync(query, ownerId);
    public Task<InventoryResult> CreateFolder(InventoryPlace parent, string name) => Inventory.CreateFolderAsync(parent.FolderId, name, parent.OwnerId);
    public Task<InventoryResult> Rename(InventoryEntry entry, string name) => Inventory.RenameAsync(entry, name);
    public Task<InventoryResult> Move(InventoryEntry entry, InventoryPlace target) => Inventory.MoveAsync(entry, target.FolderId, target.Name, target.OwnerId);
    public Task<InventoryResult> Merge(InventoryEntry folder, InventoryPlace target) => Inventory.MergeAsync(folder, target.FolderId, target.Name);
    public Task<InventoryResult> Delete(InventoryEntry entry) => Inventory.DeleteAsync(entry);
    public Task<InventoryResult> SaveItem(Slot slot, string name, InventoryPlace place) => Inventory.SaveItemAsync(slot, name, place);
    public Task<InventoryResult> SaveItemOver(Slot slot, string name, InventoryPlace place, string over)
        => Inventory.SaveItemAsync(slot, name, place, null, over);
    public Task<(string? path, string? problem)> FetchToCache(InventoryEntry entry) => Inventory.FetchToCacheAsync(entry);
    public Task<byte[]?> FetchThumbnail(InventoryEntry entry) => Inventory.FetchThumbnailAsync(entry);
    public Task<InventoryResult> KeepSentHere(InventoryEntry sent) => Inventory.KeepSentHereAsync(sent);

    public async Task<List<GroupInfo>?> Groups()
    {
        var client = Inventory.Client;
        if (client == null || !client.IsAuthenticated)
            return null;
        var mine = await client.GetMyGroups().ConfigureAwait(false);
        return mine.Success ? mine.Data ?? new List<GroupInfo>() : null;
    }

    public IReadOnlyList<FriendInfo> Friends => Engine.Current?.Social?.Friends ?? Array.Empty<FriendInfo>();
    public Task<ApiResponse<InventoryShareListing>> Shares(InventoryEntry entry) => Inventory.SharesAsync(entry);
    public Task<ApiResponse<InventoryShareListing>> Share(InventoryEntry entry, string kind, string? granteeId, string access)
        => Inventory.ShareAsync(entry, kind, granteeId, access);
    public Task<ApiResponse<InventoryShareListing>> Unshare(InventoryEntry entry, string? kind, string? granteeId)
        => Inventory.UnshareAsync(entry, kind, granteeId);
    public Task<InventoryResult> AddLink(string text, string folderId) => Inventory.AddLinkAsync(text, folderId);
}
