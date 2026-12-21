// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Threading.Tasks;
using Lumora.Nexus.Cloud.Cdn;
using Lumora.Server.Config;

namespace Lumora.Server.Host;

// Final = a refusal trying again won't change, the world closes instead of backing off - xlinka
public readonly record struct ItemFound(string? Folder, string? Refusal, bool Final);

// one read of the item with the host key before opening it: the folder a share link leaves out, whether it is a
// world at all, and whether the group lets the key's owner open it - xlinka
public static class ItemLookup
{
    public static async Task<ItemFound> FindAsync(LumoraClient client, WorldSource source)
    {
        var item = await client.GetInventoryItem(source.ItemOwner, source.Value).ConfigureAwait(false);
        if (!item.Success || item.Data is not { } data)
        {
            string? why = ItemWords.Open(item.Status, item.Error, source.ItemOwner, source.Value);
            return why != null ? new ItemFound(null, why, true)
                : new ItemFound(null, $"couldn't read item {source.Value} of {source.ItemOwner} ({(int)item.Status})", false);
        }
        if (!string.Equals(data.Kind, "World", StringComparison.OrdinalIgnoreCase))
            return new ItemFound(null, ItemWords.NotAWorld(source.Value, data.Kind), true);
        if (data.Locked)
            return new ItemFound(null, ItemWords.Locked(source.ItemOwner, source.Value), true);
        return new ItemFound(string.IsNullOrEmpty(data.FolderId) ? LumoraClient.InventoryRoot : data.FolderId, null, false);
    }
}
