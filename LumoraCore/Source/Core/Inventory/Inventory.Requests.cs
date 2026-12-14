// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Collections.Generic;
using System.Threading.Tasks;
using Lumora.Nexus.Cloud.Cdn;

namespace Lumora.Core;

public static partial class Inventory
{
    public static async Task<InventoryResult> RequestDeleteAsync(InventoryEntry entry)
    {
        var client = Client;
        if (client == null || !client.IsAuthenticated)
            return NotSignedIn();
        if (string.IsNullOrEmpty(entry.OwnerId))
            return InventoryResult.Failure(InventoryLocale.RequestOnlyGroup.Resolve());
        var asked = await client.RequestInventoryDelete(entry.OwnerId!, entry.IsFolder ? "folder" : "item", entry.Id).ConfigureAwait(false);
        if (!asked.Success)
            return InventoryResult.Failure(asked.Message ?? InventoryLocale.RequestFailed.Resolve());
        InventorySync.Touch();
        return InventoryResult.Success(InventoryLocale.RequestSent(entry.Name).Resolve());
    }

    // pending requests in a group, all of them for moderator and up, only their own for a builder
    public static async Task<(List<InventoryDeleteRequest>? requests, string? problem)> DeleteRequestsAsync(string groupId)
    {
        var client = Client;
        if (client == null || !client.IsAuthenticated)
            return (null, NotSignedIn().Message);
        var listed = await client.GetInventoryDeleteRequests(groupId).ConfigureAwait(false);
        return listed.Success ? (listed.Data ?? new List<InventoryDeleteRequest>(), null) : (null, listed.Message ?? InventoryLocale.RequestsUnread.Resolve());
    }

    public static async Task<InventoryResult> ApproveDeleteAsync(string groupId, InventoryDeleteRequest request)
    {
        var client = Client;
        if (client == null || !client.IsAuthenticated)
            return NotSignedIn();
        var done = await client.ApproveInventoryDelete(groupId, request.Id).ConfigureAwait(false);
        if (!done.Success)
            return InventoryResult.Failure(done.Message ?? InventoryLocale.DeleteFailed.Resolve());
        InventorySync.Touch();
        InventorySync.SpaceFreed();
        bool deleted = done.Data.ValueKind == System.Text.Json.JsonValueKind.Object
            && done.Data.TryGetProperty("deleted", out var flag) && flag.ValueKind == System.Text.Json.JsonValueKind.True;
        return InventoryResult.Success((deleted
            ? InventoryLocale.RequestDeleted(request.Name, request.RequestedByName)
            : InventoryLocale.RequestGone(request.Name)).Resolve());
    }

    public static async Task<InventoryResult> DropDeleteRequestAsync(string groupId, string requestId, string name, bool mine)
    {
        var client = Client;
        if (client == null || !client.IsAuthenticated)
            return NotSignedIn();
        var dropped = await client.DropInventoryDeleteRequest(groupId, requestId).ConfigureAwait(false);
        if (!dropped.Success)
            return InventoryResult.Failure(dropped.Message ?? InventoryLocale.RequestClearFailed.Resolve());
        InventorySync.Touch();
        return InventoryResult.Success((mine ? InventoryLocale.RequestWithdrawn(name) : InventoryLocale.RequestKept(name)).Resolve());
    }
}
