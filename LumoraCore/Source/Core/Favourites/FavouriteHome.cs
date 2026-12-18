// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Threading.Tasks;
using Lumora.Core.Components;
using Lumora.Core.Management;

namespace Lumora.Core;

public static class FavouriteHome
{
    private static string? _openedFor;

    // favourite home opened this run, while it's open
    public static World? Current { get; private set; }

    public static void Attach() => Favourites.Ready += OnReady;

    private static void OnReady()
    {
        var account = Favourites.Account;
        if (account == null || account == _openedFor || !Favourites.Has(FavouriteKind.Home))
            return;
        var manager = Engine.Current?.WorldManager;
        manager?.UserspaceWorld?.RunSynchronously(() =>
        {
            if (manager.IsClosing || !WorldManager.IsLocalHome(manager.FocusedWorld) || Current is { IsDestroyed: false })
                return;
            _openedFor = account;
            _ = OpenAsync(manager);
        });
    }

    private static async Task OpenAsync(WorldManager manager)
    {
        FavouriteFetched? fetched;
        try
        {
            fetched = await Task.Run(() => FavouriteFetch.FetchAsync(FavouriteKind.Home, readTree: false)).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            fetched = Favourites.Get(FavouriteKind.Home) is { } item
                ? new FavouriteFetched { Item = item, Problem = FavouriteLocale.HomeNotFetched(ex.Message).Resolve() }
                : null;
        }
        manager.UserspaceWorld?.RunSynchronously(() =>
        {
            // userspace runs what it still has queued while it is disposed at quit, home is gone by then - xlinka
            var here = manager.FocusedWorld;
            if (fetched == null || here == null || here.IsDestroyed || manager.IsClosing || !WorldManager.IsLocalHome(here))
                return;
            if (fetched.Path == null || !fetched.Ok)
            {
                here.RunSynchronously(() => FavouriteNotice.Show(here, null, FavouriteSpawn.BuiltIn(FavouriteKind.Home),
                    fetched.Problem ?? FavouriteLocale.HomeNotOpened.Resolve()));
                return;
            }
            var world = manager.OpenSavedWorld(fetched.Path, fetched.Item.Name, fromCloudRecord: true,
                access: World.WorldAccessLevel.Private);
            if (world == null)
            {
                here.RunSynchronously(() => FavouriteNotice.Show(here, null, FavouriteSpawn.BuiltIn(FavouriteKind.Home),
                    FavouriteLocale.HomeNamedNotOpened(fetched.Item.Name).Resolve()));
                return;
            }
            world.SavedItemId = fetched.Item.Id;
            world.SavedItemAccount = InventorySync.Account;
            world.SavedItemName = fetched.Item.Name;
            world.SavedItemFolder = fetched.Item.Folder;
            Current = world;
            Logging.Logger.Log($"Favourites: opened the favourite home \"{fetched.Item.Name}\"");
        });
    }
}
