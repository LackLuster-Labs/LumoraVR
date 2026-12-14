// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Threading.Tasks;
using Lumora.Core.Components;
using Lumora.Core.Math;

namespace Lumora.Core;

public static class FavouriteSpawn
{
    public static bool Allows(World world)
        => world.AllowsItemSpawning
            && world.DataModelPermissions?.AllowsDomain(world.LocalUser, DataModelPermissionDomain.Spawn) != false;

    public static bool Wanted(World? world, FavouriteKind kind)
        => world != null && !world.IsDestroyed && Favourites.Has(kind) && Allows(world);

    // done(null) = nothing to try at once, failed fetch or gone slot later. caller makes its own, check slot
    // slot should be empty, the favourite loads over it. world thread only
    public static void Fill<T>(Slot slot, FavouriteKind kind, Action<T?> done) where T : Component
    {
        var world = slot?.World;
        if (slot == null || world == null || !Wanted(world, kind))
        {
            done(null);
            return;
        }
        _ = FetchThenLoad(world, slot, kind, done);
    }

    public static Task<T?> FillAsync<T>(Slot slot, FavouriteKind kind) where T : Component
    {
        var done = new TaskCompletionSource<T?>();
        Fill<T>(slot, kind, found => done.TrySetResult(found));
        return done.Task;
    }

    // world thread
    public static void Camera(World world, bool keep, Action<PhotoCamera?> done)
    {
        var root = world.LocalUser?.Root;
        if (!Wanted(world, FavouriteKind.Camera) || world.RootSlot == null || root == null)
        {
            done(PhotoCamera.Spawn(world, keep));
            return;
        }
        Slot slot;
        using (world.EnterSpawnAllocation())
        {
            slot = world.RootSlot.AddSlot("Camera");
            if (!keep)
                slot.Persistent.Value = false;
            slot.GlobalPosition = root.HeadPosition + root.HeadRotation * (float3.Backward * 0.45f) + float3.Down * 0.08f;
            slot.GlobalRotation = root.HeadRotation;
        }
        Fill<PhotoCamera>(slot, FavouriteKind.Camera, camera =>
        {
            if (slot.IsDestroyed)
            {
                done(null);
                return;
            }
            using var own = world.EnterSpawnAllocation();
            if (camera == null)
                camera = slot.AttachComponent<PhotoCamera>();
            else
                camera.Operator.Target = world.LocalUser!;
            done(camera);
        });
    }

    public static string BuiltIn(FavouriteKind kind) => (kind switch
    {
        FavouriteKind.Avatar => FavouriteLocale.DefaultAvatar,
        FavouriteKind.Home => FavouriteLocale.HomeSpace,
        _ => FavouriteLocale.BuiltIn(kind),
    }).Resolve();

    private static async Task FetchThenLoad<T>(World world, Slot slot, FavouriteKind kind, Action<T?> done) where T : Component
    {
        FavouriteFetched? fetched;
        try
        {
            fetched = await Task.Run(() => FavouriteFetch.FetchAsync(kind)).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            fetched = Favourites.Get(kind) is { } item
                ? new FavouriteFetched { Item = item, Problem = FavouriteLocale.KindNotFetched(kind, ex.Message).Resolve() }
                : null;
        }
        world.RunSynchronously(() =>
        {
            if (slot.IsDestroyed)
            {
                done(null);
                return;
            }
            if (fetched?.Tree == null)
            {
                if (fetched?.Problem != null)
                    FavouriteNotice.Show(world, slot, BuiltIn(kind), fetched.Problem);
                done(null);
                return;
            }
            Load(world, slot, kind, fetched, done);
        });
    }

    // the slot keeps its position, name and persistence, the favourite brings the rest including its size
    private static void Load<T>(World world, Slot slot, FavouriteKind kind, FavouriteFetched fetched, Action<T?> done) where T : Component
    {
        var position = slot.LocalPosition.Value;
        var rotation = slot.LocalRotation.Value;
        var name = slot.Name.Value;
        var persistent = slot.Persistent.Value;
        string favourite = fetched.Item.Name;
        try
        {
            slot.LoadObjectStaged(fetched.Tree!, world.EnterSpawnAllocation, started =>
            {
                started.LocalPosition.Value = position;
                started.LocalRotation.Value = rotation;
                started.Name.Value = name;
                started.Persistent.Value = persistent;
            }, loaded =>
            {
                if (slot.IsDestroyed)
                {
                    done(null);
                    return;
                }
                var found = loaded == null ? null : slot.GetComponentInChildren<T>();
                if (found == null)
                    FavouriteNotice.Show(world, slot, BuiltIn(kind), FavouriteLocale.DidNotLoad(kind, favourite).Resolve());
                done(found);
            });
        }
        catch (Exception ex)
        {
            FavouriteNotice.Show(world, slot, BuiltIn(kind), FavouriteLocale.DidNotLoadWhy(kind, favourite, ex.Message).Resolve());
            done(null);
        }
    }
}
