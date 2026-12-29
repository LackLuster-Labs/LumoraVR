// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Threading.Tasks;
using Lumora.Core.Persistence;

namespace Lumora.Core;

public sealed class FavouriteFetched
{
    public required FavouriteItem Item;
    public DataTreeDictionary? Tree;
    public string? Path;
    public string? Problem;

    public bool Ok => Problem == null;
}

public static class FavouriteFetch
{
    // null when the signed-in account has no favourite of that kind
    public static async Task<FavouriteFetched?> FetchAsync(FavouriteKind kind, bool readTree = true)
    {
        if (Favourites.Get(kind) is not { } item)
            return null;
        var (entry, gone) = await LocateAsync(item).ConfigureAwait(false);
        if (gone)
            return new FavouriteFetched { Item = item, Problem = FavouriteLocale.Gone(kind, item.Name).Resolve() };
        if (entry is { } found)
            Favourites.Seen(kind, found);

        var (path, problem) = await Inventory.FetchToCacheAsync(entry ?? item.ToEntry()).ConfigureAwait(false);
        if (path == null)
            return new FavouriteFetched { Item = item, Problem = FavouriteLocale.NotFetched(kind, item.Name, problem ?? FavouriteLocale.NoReason.Resolve()).Resolve() };
        if (!readTree)
            return new FavouriteFetched { Item = item, Path = path };

        DataTreeDictionary? tree = null;
        try
        {
            tree = Inventory.ReadItem(path);
        }
        catch (Exception ex)
        {
            problem = ex.Message;
        }
        if (tree == null)
            return new FavouriteFetched
            {
                Item = item,
                Path = path,
                Problem = (problem != null
                ? FavouriteLocale.UnreadableWhy(kind, item.Name, problem)
                : FavouriteLocale.Unreadable(kind, item.Name)).Resolve()
            };
        if (!FavouriteFit.Holds(tree, kind))
            return new FavouriteFetched { Item = item, Path = path, Problem = FavouriteLocale.Emptied(kind, item.Name).Resolve() };
        return new FavouriteFetched { Item = item, Tree = tree, Path = path };
    }

    private static async Task<(InventoryEntry? entry, bool gone)> LocateAsync(FavouriteItem item)
    {
        if (item.Owner == null && InventorySync.Find(item.Id) is { } row && row.State != InventoryRowState.Synced)
            return (row.ToEntry(), false);

        if (item.Owner == null)
        {
            var folder = await Inventory.ListAsync(item.Folder ?? Inventory.Root).ConfigureAwait(false);
            if (Pick(folder, item, out bool unshared) is { } here)
                return (here, false);
            if (string.IsNullOrWhiteSpace(item.Name))
                return (null, false);
            var search = await Inventory.SearchAsync(item.Name).ConfigureAwait(false);
            if (Pick(search, item, out unshared) is { } there)
                return (there, false);
            return (null, search.Problem == null);
        }

        bool answered = false;
        if (item.ViaFolder != null)
        {
            var through = await Inventory.ListAsync(item.ViaFolder).ConfigureAwait(false);
            if (Pick(through, item, out bool unshared) is { } kept)
                return (kept, false);
            if (unshared)
                return (null, true);
        }
        if (item.Folder != null)
        {
            var theirs = await Inventory.ListAsync(item.Folder, item.Owner).ConfigureAwait(false);
            if (Pick(theirs, item, out _) is { } here)
                return (here, false);
        }
        if (!string.IsNullOrWhiteSpace(item.Name))
        {
            var mine = await Inventory.SearchAsync(item.Name).ConfigureAwait(false);
            if (Pick(mine, item, out bool unshared) is { } reaching)
                return (reaching, false);
            if (unshared)
                return (null, true);
            answered = mine.Problem == null;
            var theirs = await Inventory.SearchAsync(item.Name, item.Owner).ConfigureAwait(false);
            if (Pick(theirs, item, out _) is { } there)
                return (there, false);
        }
        return (null, answered);
    }

    private static InventoryEntry? Pick(InventoryListing listing, FavouriteItem item, out bool unshared)
    {
        unshared = false;
        foreach (var entry in listing.Entries)
        {
            if (!item.Is(entry))
                continue;
            if (entry.Link != null && entry.LinkAccess == InventoryAccess.None)
            {
                unshared = true;
                continue;
            }
            return entry;
        }
        return null;
    }
}
