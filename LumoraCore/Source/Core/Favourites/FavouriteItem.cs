// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;

namespace Lumora.Core;

public readonly record struct FavouriteItem(string Id, string Hash, string Name, string? Folder, bool IsWorld, string ItemKind,
    string? Owner = null, string? Via = null, string? ViaFolder = null)
{
    public static FavouriteItem From(in InventoryEntry entry)
    {
        bool through = entry.Link != null;
        return new(entry.TargetId, entry.Hash, entry.Name, through ? null : entry.FolderId, entry.Kind == InventoryEntryKind.World,
            entry.ItemKind, entry.TargetOwnerId, through ? entry.Id : null, through ? entry.FolderId : null);
    }

    // true for the item itself or a row linking to it
    public bool Is(in InventoryEntry entry)
        => !entry.IsFolder && entry.TargetId == Id && string.Equals(entry.TargetOwnerId, Owner, StringComparison.Ordinal);

    public InventoryEntry ToEntry()
        => new(Id, Name, IsWorld ? InventoryEntryKind.World : InventoryEntryKind.Item, DateTime.MinValue, 0, 0,
            ItemKind, Hash, null, Folder ?? Inventory.Root, null)
        { OwnerId = Owner };
}
