// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Net;
using System.Threading.Tasks;
using Lumora.Core.Components;
using Lumora.Core.Components.Avatar;
using Lumora.Core.Components.Import;
using Lumora.Core.Components.UI;
using Lumora.Core.Localization;
using Lumora.Core.Logging;
using Lumora.Core.Math;

namespace Lumora.Core;

// puts a saved item down in front of you in the world you are in. the inventory screen and the market both spawn
// through here, so the load, the undo and the readout are the same whoever pressed it -xlinka
public static class InventorySpawn
{
    public enum Step
    {
        Fetching,
        Placed,
        Refused,
    }

    // Spawned is set on Placed, it belongs to its own world's thread
    public readonly record struct Report(Step Step, LocaleText Words, Slot? Spawned = null)
    {
        public bool Ended => Step is Step.Placed or Step.Refused;
    }

    // empty = items may be spawned in world
    public static LocaleText RefusedHere(World? world)
    {
        if (world == null || world.IsDestroyed)
            return InventoryScreenLocale.NoWorldManager;
        if (!world.AllowsItemSpawning
            || world.DataModelPermissions?.AllowsDomain(world.LocalUser, DataModelPermissionDomain.Spawn) == false)
            return InventoryScreenLocale.NoSpawning;
        return default;
    }

    public static float3 InFront(World world)
    {
        var root = world.LocalUser?.Root;
        return root?.HeadSlot != null
            ? root.HeadPosition + root.HeadRotation * (float3.Backward * 1.0f)
            : new float3(0f, 1f, 0f);
    }

    // ui = the world of the screen asking, every report comes on its update. it lands in the focused world
    public static void Start(World ui, InventoryEntry entry, Action<Report> tell,
        Func<InventoryEntry, IProgress<float>?, Task<(string? path, string? problem)>>? fetch = null)
    {
        var world = AvatarWear.FocusedWorld;
        var refused = RefusedHere(world);
        if (world == null || !refused.IsEmpty)
        {
            tell(new Report(Step.Refused, refused.IsEmpty ? InventoryScreenLocale.NoWorldManager : refused));
            return;
        }
        if (entry.Mature && !MatureContent.Allows(world))
        {
            tell(new Report(Step.Refused, ItemInfoLocale.MatureRefused));
            return;
        }
        tell(new Report(Step.Fetching, InventoryScreenLocale.Fetching(entry.Name)));
        object? readout = ModelImportIndicator.Show(world, null, SpawnLocale.Spawning, entry.Name);
        ModelImportIndicator.Report(new ImportProgress(ImportStage.Fetching, 0.1f), readout);
        void Tell(Report report) => ui.RunSynchronously(() => tell(report));
        void Refuse(LocaleText why)
        {
            ModelImportIndicator.Fail(why, readout);
            Tell(new Report(Step.Refused, why));
        }
        var get = fetch ?? Inventory.FetchToCacheAsync;
        _ = Task.Run(async () =>
        {
            (string? path, string? problem) fetched;
            try
            {
                fetched = await get(entry, null).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                Logger.Warn($"InventorySpawn: {ex.GetBaseException().GetType().Name} fetching {entry.Id}");
                Refuse(InventoryScreenLocale.DownloadFailed);
                return;
            }
            if (fetched.path == null)
            {
                Refuse(fetched.problem != null ? LocaleText.Plain(fetched.problem) : InventoryScreenLocale.DownloadFailed);
                return;
            }
            var target = AvatarWear.FocusedWorld ?? world;
            if (target.IsDestroyed)
            {
                Refuse(InventoryScreenLocale.WorldGone);
                return;
            }
            // the focused world changed while it came down, the readout goes along
            if (!ReferenceEquals(target, world))
            {
                ModelImportIndicator.Dismiss(readout);
                readout = ModelImportIndicator.Show(target, null, SpawnLocale.Spawning, entry.Name);
            }
            Place(target, fetched.path, entry, readout,
                spawned => Tell(new Report(Step.Placed, InventoryScreenLocale.InFront(entry.Name), spawned)),
                why => Tell(new Report(Step.Refused, why)));
        });
    }

    // an item of this account known only by its id, a Market copy say
    public static void StartById(World ui, string itemId, string name, Action<Report> tell)
    {
        tell(new Report(Step.Fetching, InventoryScreenLocale.Fetching(name)));
        _ = Task.Run(async () =>
        {
            var client = Inventory.Client;
            string? account = InventorySync.Account;
            if (client is not { IsAuthenticated: true } || string.IsNullOrEmpty(account))
            {
                ui.RunSynchronously(() => tell(new Report(Step.Refused, InventoryLocale.NotSignedIn)));
                return;
            }
            var row = await client.GetInventoryItem(account, itemId).ConfigureAwait(false);
            ui.RunSynchronously(() =>
            {
                if (row is { Success: true, Data: { } item })
                    Start(ui, Inventory.EntryOf(item, null), tell);
                else
                    tell(new Report(Step.Refused, row.Status == HttpStatusCode.NotFound ? AvatarWearLocale.Gone(name) : InventoryLocale.Unreachable));
            });
        });
    }

    // the file is on this machine already. the load runs on the target world's own update, a write from another
    // world's thread gets refused mid spawn. done and refused come on the target world or on the caller's thread,
    // hand them on yourself -xlinka
    public static void Place(World world, string path, InventoryEntry entry, object? readout, Action<Slot> done, Action<LocaleText> refused)
    {
        void Refuse(LocaleText why)
        {
            ModelImportIndicator.Fail(why, readout);
            refused(why);
        }
        var here = RefusedHere(world);
        if (!here.IsEmpty)
        {
            Refuse(here);
            return;
        }
        _ = Task.Run(() => Inventory.ReadItem(path)).ContinueWith(read =>
        {
            if (read.Exception != null)
                Logger.Warn($"InventorySpawn: {entry.Id} didn't read: {read.Exception.GetBaseException().Message}");
            var tree = read.Status == TaskStatus.RanToCompletion ? read.Result : null;
            if (tree == null || world.IsDestroyed)
            {
                Refuse(InventoryScreenLocale.CouldNotLoad(entry.Name));
                return;
            }
            world.RunSynchronously(() =>
            {
                // older records don't carry the 18+ flag, so the fetched tree is checked too
                if (!world.IsDestroyed && MatureContent.RefusesWhole(world, tree))
                {
                    Refuse(ItemInfoLocale.MatureRefused);
                    return;
                }
                var loading = !world.IsDestroyed
                    ? Inventory.LoadItemStaged(world, tree, entry.Name, started => started.GlobalPosition = InFront(world), loaded =>
                    {
                        if (loaded == null)
                        {
                            Refuse(InventoryScreenLocale.CouldNotLoad(entry.Name));
                            return;
                        }
                        InspectorUndo.Record(world, SlotExistenceUndoBatch.Created(world, new[] { loaded }, UndoLocale.SpawnItem));
                        // noted so putting it on by hand later still counts as this entry
                        if (entry.IsAvatar)
                            AvatarWear.Note(OwnParts.Component<AvatarForm>(loaded)?.Slot ?? loaded, entry);
                        ModelImportIndicator.Follow(readout, loaded, SpawnLocale.InFront, SpawnLocale.Spawned);
                        done(loaded);
                    })
                    : null;
                if (loading == null)
                    Refuse(InventoryScreenLocale.CouldNotLoad(entry.Name));
            });
        });
    }
}
