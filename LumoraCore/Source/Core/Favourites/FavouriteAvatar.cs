// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Lumora.Core.Components;
using Lumora.Core.Components.Avatar;
using Lumora.Core.Math;

namespace Lumora.Core;

public static class FavouriteAvatar
{
    private static readonly HashSet<World> Wearing = new();
    private static string? _signedInFor;

    public static void Attach() => Favourites.Ready += OnReady;

    // called once the local user's body is built in this world. world thread
    public static void Arrived(World world)
    {
        if (Favourites.Has(FavouriteKind.Avatar))
            Wear(world);
    }

    private static void OnReady()
    {
        var account = Favourites.Account;
        if (account == null || account == _signedInFor || !Favourites.Has(FavouriteKind.Avatar))
            return;
        _signedInFor = account;
        var manager = Engine.Current?.WorldManager;
        manager?.UserspaceWorld?.RunSynchronously(() =>
        {
            foreach (var world in new List<World>(manager.Worlds))
            {
                if (world != null && !world.IsDestroyed && !ReferenceEquals(world, manager.UserspaceWorld))
                    world.RunSynchronously(() => Wear(world));
            }
        });
    }

    private static AvatarEquipManager? ManagerIn(World world)
        => world.LocalUser?.Root?.GetRegisteredComponent<AvatarEquipManager>();

    private static void Wear(World world)
    {
        if (world.IsDestroyed || Wearing.Contains(world) || !Favourites.Has(FavouriteKind.Avatar))
            return;
        // hosted world gets its mode just before Running, a body can build earlier, only read this once running
        if (world.State != World.WorldState.Running)
        {
            world.RunInUpdates(10, () => Wear(world));
            return;
        }
        var manager = ManagerIn(world);
        if (manager == null || manager.IsDestroyed)
        {
            // the body can turn up before its equip manager
            world.RunInUpdates(10, () => Wear(world));
            return;
        }
        if (!manager.IsUsingDefaultAvatar.Value || !AvatarAssembler.FavouriteAllowed(world))
            return;
        Wearing.Add(world);
        _ = FetchThenWear(world);
    }

    private static async Task FetchThenWear(World world)
    {
        FavouriteFetched? fetched;
        try
        {
            fetched = await Task.Run(() => FavouriteFetch.FetchAsync(FavouriteKind.Avatar)).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            fetched = Favourites.Get(FavouriteKind.Avatar) is { } item
                ? new FavouriteFetched { Item = item, Problem = FavouriteLocale.AvatarNotFetched(ex.Message).Resolve() }
                : null;
        }
        world.RunSynchronously(() =>
        {
            var manager = ManagerIn(world);
            if (fetched == null || world.IsDestroyed)
            {
                Wearing.Remove(world);
                return;
            }
            if (manager == null || manager.IsDestroyed)
            {
                Wearing.Remove(world);
                Wear(world);
                return;
            }
            if (fetched.Tree == null)
            {
                Wearing.Remove(world);
                FavouriteNotice.Show(world, null, FavouriteSpawn.BuiltIn(FavouriteKind.Avatar), fetched.Problem ?? FavouriteLocale.AvatarDidNotLoad.Resolve());
                return;
            }
            // another avatar got worn while this downloaded
            if (!manager.IsUsingDefaultAvatar.Value)
            {
                Wearing.Remove(world);
                return;
            }
            if (MatureContent.RefusesWhole(world, fetched.Tree, avatar: true))
            {
                Wearing.Remove(world);
                FavouriteNotice.Show(world, null, FavouriteSpawn.BuiltIn(FavouriteKind.Avatar), ItemInfoLocale.MatureAvatar.Resolve());
                return;
            }
            string name = fetched.Item.Name;
            // the world stays marked till the load lands, a second request mid-load would load a second copy -xlinka
            Action<Slot?> wear = loaded =>
            {
                Wearing.Remove(world);
                var wearer = manager.IsDestroyed ? ManagerIn(world) : manager;
                if (loaded == null)
                {
                    if (manager.IsDestroyed && !world.IsDestroyed)
                        Wear(world);
                    else
                        FavouriteNotice.Show(world, null, FavouriteSpawn.BuiltIn(FavouriteKind.Avatar), FavouriteLocale.DidNotLoad(FavouriteKind.Avatar, name).Resolve());
                    return;
                }
                // the world's pick can land after the fetch started
                if (wearer == null || wearer.IsDestroyed)
                {
                    if (!loaded.IsDestroyed)
                        loaded.Destroy();
                    Wear(world);
                    return;
                }
                if (!wearer.IsUsingDefaultAvatar.Value || !AvatarAssembler.FavouriteAllowed(world))
                {
                    loaded.Destroy();
                    return;
                }
                if (!wearer.EquipAvatar(loaded, replaceCurrent: true))
                {
                    if (!loaded.IsDestroyed)
                        loaded.Destroy();
                    FavouriteNotice.Show(world, null, FavouriteSpawn.BuiltIn(FavouriteKind.Avatar), FavouriteLocale.AvatarWouldNotGoOn(name).Resolve());
                    return;
                }
                AvatarWear.Note(wearer.EquippedAvatar ?? wearer.CurrentAvatar.Target, fetched.Item.ToEntry());
            };
            var spawned = FavouriteSpawn.Allows(world)
                ? Inventory.LoadItemStaged(world, fetched.Tree, name, slot => slot.GlobalPosition = InFront(world), wear)
                : manager.LoadToWear(fetched.Tree, name, wear);
            if (spawned == null)
            {
                Wearing.Remove(world);
                FavouriteNotice.Show(world, null, FavouriteSpawn.BuiltIn(FavouriteKind.Avatar), FavouriteLocale.DidNotLoad(FavouriteKind.Avatar, name).Resolve());
            }
        });
    }

    private static float3 InFront(World world)
    {
        var root = world.LocalUser?.Root;
        return root?.HeadSlot != null
            ? root.HeadPosition + root.HeadRotation * (float3.Backward * 1.0f)
            : new float3(0f, 1f, 0f);
    }
}
