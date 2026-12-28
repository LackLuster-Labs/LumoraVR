// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Threading.Tasks;
using Lumora.Core.Localization;
using Lumora.Core.Management;

namespace Lumora.Core;

public static class SavedWorldLink
{
    public static readonly LocaleText NotYours = "Worlds.Link.NotYours".AsLocale("in someone's inventory");
    public static readonly LocaleText Missing = "Worlds.Link.Missing".AsLocale("no longer in the inventory");
    public static readonly LocaleText NeedsSignIn = "Worlds.Link.NeedsSignIn".AsLocale("sign in to open it");

    // returns a refusal to show, or null when the world is on its way. fetches off the world thread
    public static async Task<string?> OpenAsync(string itemId, string ownerId, string folderId, string name, WorldHostChoices? choices = null)
        => (await OpenWorldAsync(itemId, ownerId, folderId, name, choices).ConfigureAwait(false)).Refusal;

    // same, with the world it opened when there is one
    public static async Task<(World? World, string? Refusal)> OpenWorldAsync(string itemId, string ownerId, string folderId, string name,
        WorldHostChoices? choices = null, bool focus = true)
    {
        var manager = Engine.Current?.WorldManager;
        var userspace = manager?.UserspaceWorld;
        var account = InventorySync.Account;
        if (manager == null || userspace == null || string.IsNullOrEmpty(account))
            return (null, NeedsSignIn.Resolve());

        bool own = string.Equals(ownerId, account, StringComparison.Ordinal);
        var listing = own
            ? await Inventory.ListAsync(folderId).ConfigureAwait(false)
            : await Inventory.ListAsync(folderId, ownerId).ConfigureAwait(false);
        InventoryEntry? found = null;
        var access = listing.Access;
        foreach (var entry in listing.Entries)
        {
            if (string.Equals(entry.Id, itemId, StringComparison.Ordinal))
                found = entry;
        }
        if (found == null && !string.IsNullOrWhiteSpace(name))
        {
            var search = own
                ? await Inventory.SearchAsync(name).ConfigureAwait(false)
                : await Inventory.SearchAsync(name, ownerId).ConfigureAwait(false);
            access = search.Access;
            foreach (var entry in search.Entries)
            {
                if (string.Equals(entry.Id, itemId, StringComparison.Ordinal))
                    found = entry;
            }
            if (found == null)
                return (null, (own ? Missing : NotYours).Resolve());
        }
        if (found is not { } entryFound)
            return (null, (own ? Missing : NotYours).Resolve());

        var (path, problem) = await Inventory.FetchToCacheAsync(entryFound).ConfigureAwait(false);
        if (path == null)
            return (null, problem ?? Missing.Resolve());

        var opened = new TaskCompletionSource<(World?, string?)>(TaskCreationOptions.RunContinuationsAsynchronously);
        userspace.RunSynchronously(() =>
        {
            var world = manager.OpenSavedWorld(path, choices?.SessionName ?? entryFound.Name, fromCloudRecord: true, access: choices?.Access, loaded: w =>
            {
                choices?.Apply(w, entryFound.Name);
                PublishedWorlds.FollowSave(w, entryFound.Id);
            }, focus: focus, fixedPort: choices?.Port, mature: choices?.Mature == true);
            // only an item this account may change gets saved over and named by Publish. a look only one, like the
            // librarys to a player, hosts as theirs and a save makes their own copy, same as Open in the inventory
            if (world != null && access.CanChange())
            {
                world.SavedItemId = entryFound.Id;
                world.SavedItemAccount = account;
                world.SavedItemName = entryFound.Name;
                world.SavedItemFolder = entryFound.FolderId;
                world.SavedItemOwner = own ? null : ownerId;
            }
            opened.TrySetResult(world == null ? (null, Missing.Resolve()) : (world, null));
        });
        return await opened.Task.ConfigureAwait(false);
    }
}
