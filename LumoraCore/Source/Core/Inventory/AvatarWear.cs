// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Threading.Tasks;
using Lumora.Core.Components;
using Lumora.Core.Components.Avatar;
using Lumora.Core.Components.Import;
using Lumora.Core.Components.UI;
using Lumora.Core.Localization;
using Lumora.Core.Logging;
using Lumora.Core.Math;
using Lumora.Core.Security;

namespace Lumora.Core;

// puts a saved avatar on in the world you are in and knows which saved one you have on. the inventory, the avatars
// page and the quick menu all go through here -xlinka
public static class AvatarWear
{
    public enum Step
    {
        Fetching,
        PuttingOn,
        Worn,
        // loaded into the world but not equipped
        Standing,
        Refused,
    }

    // Fraction = share downloaded 0 to 1, below 0 = no progress to show
    // Avatar = the one left standing, for a fetch that only stands it in the world
    public readonly record struct Report(Step Step, LocaleText Words, float Fraction = -1f, Slot? Avatar = null)
    {
        public bool Ended => Step is Step.Worn or Step.Standing or Step.Refused;
    }

    // Folder = where the item sits. Own = this account's item itself, not a link to one. Market = a Market-folder copy,
    // which stays as it came
    private sealed record Saved(string EntryId, string? OwnerId, string TargetId, string Name, string Folder, bool Own, bool Market = false);

    // keyed weakly by the worn slot, so an entry goes with the avatar and nothing leaks between worlds
    private static readonly ConditionalWeakTable<Slot, Saved> From = new();

    public static World? FocusedWorld
    {
        get
        {
            var world = Engine.Current?.WorldManager?.FocusedWorld;
            return world != null && !world.IsDestroyed && !world.IsUserspace ? world : null;
        }
    }

    private static AvatarEquipManager? ManagerIn(World? world)
        => world?.LocalUser?.Root?.GetRegisteredComponent<AvatarEquipManager>();

    // empty = an avatar can be put on here
    public static LocaleText RefusedHere(World? world)
    {
        if (world == null)
            return AvatarWearLocale.NoWorld;
        if (ManagerIn(world) is not { IsDestroyed: false })
            return AvatarWearLocale.NoBody;
        if (world.DataModelPermissions?.AllowsFeature(world.LocalUser, DataModelPermissionFeature.SwapAvatar) == false)
            return AvatarWearLocale.WorldDecides;
        return default;
    }

    // null while the built-in avatar is worn
    public static Slot? WornIn(World? world)
    {
        var manager = ManagerIn(world);
        if (manager == null || manager.IsDestroyed || manager.IsUsingDefaultAvatar.Value)
            return null;
        var slot = manager.EquippedAvatar ?? manager.CurrentAvatar.Target;
        return slot != null && !slot.IsDestroyed ? slot : null;
    }

    private static Saved? SavedOf(Slot? worn) => worn != null && From.TryGetValue(worn, out var saved) ? saved : null;

    // also true for a link to the same item
    public static bool IsWorn(in InventoryEntry entry)
        => SavedOf(WornIn(FocusedWorld)) is { } saved && saved.TargetId == entry.TargetId && SameOwner(saved.OwnerId, entry.TargetOwnerId);

    public static bool IsWorn(string entryId)
        => SavedOf(WornIn(FocusedWorld)) is { } saved && (saved.EntryId == entryId || saved.TargetId == entryId);

    // null when the worn avatar never came out of the inventory or is gone from it
    public static AvatarShelf.Avatar? WornAvatar(World? world)
        => SavedOf(WornIn(world)) is { } saved ? AvatarShelf.Current.Find(saved.EntryId) ?? AvatarShelf.Current.FindTarget(saved.OwnerId, saved.TargetId) : null;

    public static void Note(Slot? worn, in InventoryEntry entry)
    {
        if (worn != null && !worn.IsDestroyed)
            From.AddOrUpdate(worn, new Saved(entry.Id, entry.TargetOwnerId, entry.TargetId, entry.Name, entry.FolderId,
                entry.Link == null && (string.IsNullOrEmpty(entry.OwnerId) || entry.OwnerId == InventorySync.Account),
                !string.IsNullOrEmpty(entry.MarketListing)));
    }

    // a save made from the worn avatar, the next one can go over it
    public static void NoteSaved(Slot? worn, string? itemId, string name, string folder)
    {
        if (worn != null && !worn.IsDestroyed && !string.IsNullOrEmpty(itemId))
            From.AddOrUpdate(worn, new Saved(itemId, null, itemId, name, folder, true));
    }

    // the item of this account the worn avatar came from, null when there is none. Market = a Market-folder copy, never
    // saved over, a save of it goes in beside it as a new item
    public static (string Id, string Name, InventoryPlace Place, bool Market)? OwnItem(World? world) => OwnItemOf(WornIn(world));

    // the same for any avatar that came out of the inventory, standing or worn
    public static (string Id, string Name, InventoryPlace Place, bool Market)? OwnItemOf(Slot? avatar)
    {
        if (SavedOf(avatar) is not { Own: true } saved)
            return null;
        // the shelf knows when it was renamed or moved since
        if (AvatarShelf.Current.Find(saved.EntryId) is { } now)
            return (saved.EntryId, now.Name, new InventoryPlace(null, now.Entry.FolderId, string.Empty),
                saved.Market || !string.IsNullOrEmpty(now.Entry.MarketListing));
        return (saved.EntryId, saved.Name, new InventoryPlace(null, saved.Folder, string.Empty), saved.Market);
    }

    private static bool SameOwner(string? a, string? b)
        => string.Equals(string.IsNullOrEmpty(a) ? null : a, string.IsNullOrEmpty(b) ? null : b, StringComparison.Ordinal);

    public static void StartById(World ui, string entryId, string name, Action<Report> tell)
    {
        if (AvatarShelf.Current.Find(entryId) is { } held)
        {
            Start(ui, held.Entry, tell);
            return;
        }
        tell(new Report(Step.Fetching, InventoryScreenLocale.Fetching(name)));
        _ = Task.Run(async () =>
        {
            AvatarShelf.Want();
            for (int i = 0; i < 100 && AvatarShelf.Current.State == AvatarShelf.Progress.Loading && AvatarShelf.Current.Find(entryId) == null; i++)
                await Task.Delay(200).ConfigureAwait(false);
            var found = AvatarShelf.Current.Find(entryId);
            ui.RunSynchronously(() =>
            {
                if (found is { } avatar)
                    Start(ui, avatar.Entry, tell);
                else
                    tell(new Report(Step.Refused, AvatarShelf.Current.State switch
                    {
                        AvatarShelf.Progress.SignedOut => AvatarWearLocale.SignedOut,
                        AvatarShelf.Progress.Ready => AvatarWearLocale.Gone(name),
                        _ => AvatarWearLocale.Unreachable,
                    }));
            });
        });
    }

    // ui = the world of the screen asking, every report comes on its update
    // the readout only covers the fetch, once equipped the avatar's own arrival shows
    // fetched and put down in front of the person instead of worn, the report that ends it carries the avatar
    public static void Stand(World ui, InventoryEntry entry, Action<Report> tell)
        => Start(ui, entry, tell, stand: true);

    public static void Start(World ui, InventoryEntry entry, Action<Report> tell,
        Func<InventoryEntry, IProgress<float>?, Task<(string? path, string? problem)>>? fetch = null, bool stand = false)
    {
        var world = Engine.Current?.WorldManager?.FocusedWorld;
        if (world == null)
        {
            tell(new Report(Step.Refused, InventoryScreenLocale.NoWorldManager));
            return;
        }
        if (entry.Mature && !MatureContent.Allows(world))
        {
            tell(new Report(Step.Refused, ItemInfoLocale.MatureRefused));
            return;
        }
        var run = new Run(ui, world, entry, tell) { Stand = stand };
        run.Tell(Step.Fetching, InventoryScreenLocale.Fetching(entry.Name));
        run.Readout = ModelImportIndicator.Show(world, null, SpawnLocale.PuttingOn, entry.Name);
        ModelImportIndicator.Report(new ImportProgress(ImportStage.Fetching, 0.1f), run.Readout);
        var get = fetch ?? Inventory.FetchToCacheAsync;
        run.Then(Task.Run(() => get(entry, run)), InventoryScreenLocale.DownloadFailed, fetched => Fetched(run, fetched.path, fetched.problem));
    }

    private sealed class Run : IProgress<float>
    {
        public readonly World Ui;
        public readonly InventoryEntry Entry;
        private readonly Action<Report> _tell;
        private int _told = -1;
        public World World;
        public object? Readout;
        public bool Stand;

        public Run(World ui, World world, InventoryEntry entry, Action<Report> tell)
        {
            Ui = ui;
            World = world;
            Entry = entry;
            _tell = tell;
        }

        // called on the download's threads, only passes on steps of a twentieth
        public void Report(float value)
        {
            int step = (int)(System.Math.Clamp(value, 0f, 1f) * 20f);
            if (step <= System.Threading.Volatile.Read(ref _told))
                return;
            System.Threading.Interlocked.Exchange(ref _told, step);
            ModelImportIndicator.Report(new ImportProgress(ImportStage.Fetching, 0.1f + 0.4f * value), Readout);
            Ui.RunSynchronously(() => _tell(new Report(Step.Fetching, InventoryScreenLocale.Fetching(Entry.Name), value)));
        }

        public void Tell(Step step, in LocaleText words) => _tell(new Report(step, words));

        public void TellLater(Step step, LocaleText words, Slot? avatar = null) => Ui.RunSynchronously(() => _tell(new Report(step, words, -1f, avatar)));

        // card = a shorter line for the spawn card, empty = the same words
        public void Refuse(in LocaleText why, in LocaleText card = default)
        {
            Tell(Step.Refused, why);
            ModelImportIndicator.Fail(card.IsEmpty ? why : card, Readout);
        }

        public void RefuseLater(LocaleText why, LocaleText card = default) => Ui.RunSynchronously(() => Refuse(why, card));

        // the real error only goes to the log, the screen gets the plain sentence in failed
        public void Then<T>(Task<T> task, LocaleText failed, Action<T> then)
        {
            _ = task.ContinueWith(t =>
            {
                if (t.Status == TaskStatus.RanToCompletion)
                    Ui.RunSynchronously(() => then(t.Result));
                else
                {
                    Logger.Warn($"AvatarWear: {t.Exception?.GetBaseException().GetType().Name}");
                    RefuseLater(failed);
                }
            });
        }
    }

    private static void Fetched(Run run, string? path, string? problem)
    {
        if (path == null)
        {
            run.Refuse(problem != null ? LocaleText.Plain(problem) : InventoryScreenLocale.DownloadFailed);
            return;
        }
        var target = Engine.Current?.WorldManager?.FocusedWorld ?? run.World;
        if (target.IsDestroyed)
        {
            run.Refuse(InventoryScreenLocale.WorldGone);
            return;
        }
        // the focused world changed during the download, so the readout moves there too
        if (!ReferenceEquals(target, run.World))
        {
            ModelImportIndicator.Dismiss(run.Readout);
            run.Readout = ModelImportIndicator.Show(target, null, SpawnLocale.PuttingOn, run.Entry.Name);
            run.World = target;
        }
        run.Tell(Step.PuttingOn, AvatarWearLocale.PuttingOn(run.Entry.Name));
        run.Then(Task.Run(() => Inventory.ReadItem(path)), AvatarWearLocale.Broken, tree => PutOn(run, tree));
    }

    // has to run on the avatar's own world update. the screen updates in another world and the target's sync thread
    // can hold its lock right then, a write from here gets refused mid spawn - xlinka
    private static void PutOn(Run run, Persistence.DataTreeDictionary? tree)
    {
        var world = run.World;
        var entry = run.Entry;
        var manager = ManagerIn(world);
        if (manager == null)
        {
            run.Refuse(InventoryScreenLocale.NothingToWear);
            return;
        }
        if (tree == null || world.IsDestroyed || manager.IsDestroyed)
        {
            run.Refuse(InventoryScreenLocale.CouldNotLoad(entry.Name));
            return;
        }
        LocaleText Why(in LocaleText plain) => SealedBy(tree, world) ?? plain;
        bool spawns = world.AllowsItemSpawning && world.DataModelPermissions?.AllowsDomain(world.LocalUser, DataModelPermissionDomain.Spawn) != false;
        world.RunSynchronously(() =>
        {
            if (world.IsDestroyed || manager.IsDestroyed)
            {
                run.RefuseLater(InventoryScreenLocale.CouldNotLoad(entry.Name));
                return;
            }
            // older records don't carry the 18+ flag, so the fetched tree is checked too
            if (MatureContent.RefusesWhole(world, tree, avatar: true))
            {
                run.RefuseLater(ItemInfoLocale.MatureRefused);
                return;
            }
            if (run.Stand && !spawns)
            {
                run.RefuseLater(ImportLocale.NoSpawning);
                return;
            }
            // equip isnt spawn, where props are refused the avatar still loads straight onto the user
            var loading = spawns
                ? Inventory.LoadItemStaged(world, tree, entry.Name, slot => slot.GlobalPosition = InFront(world), loaded =>
                {
                    if (loaded == null)
                    {
                        run.RefuseLater(Why(InventoryScreenLocale.CouldNotLoad(entry.Name)));
                        return;
                    }
                    loaded.GlobalPosition = InFront(world);
                    if (run.Stand)
                    {
                        Note(loaded, entry);
                        InspectorUndo.Record(world, SlotExistenceUndoBatch.Created(world, new[] { loaded }, UndoLocale.SpawnItem));
                        ModelImportIndicator.Hide(run.Readout, SpawnLocale.Spawned, SpawnLocale.Spawned);
                        run.TellLater(Step.Standing, SpawnLocale.Spawned, loaded);
                        return;
                    }
                    if (Equip(manager, loaded, run))
                        return;
                    InspectorUndo.Record(world, SlotExistenceUndoBatch.Created(world, new[] { loaded }, UndoLocale.SpawnItem));
                    var why = manager.Refusal;
                    if (why.IsEmpty)
                    {
                        ModelImportIndicator.Follow(run.Readout, loaded, SpawnLocale.WouldNotEquip, SpawnLocale.Spawned);
                        run.TellLater(Step.Standing, Why(InventoryScreenLocale.WouldNotEquip(entry.Name)));
                        return;
                    }
                    ModelImportIndicator.Follow(run.Readout, loaded, why, SpawnLocale.WouldNotEquip);
                    run.TellLater(Step.Standing, AvatarWearLocale.StandingWhy(entry.Name, why));
                })
                : manager.LoadToWear(tree, entry.Name, loaded =>
                {
                    if (loaded != null && Equip(manager, loaded, run))
                        return;
                    var why = loaded != null ? manager.Refusal : default;
                    if (loaded != null && !loaded.IsDestroyed)
                        loaded.Destroy();
                    if (why.IsEmpty)
                        run.RefuseLater(Why(InventoryScreenLocale.WouldNotGoOn(entry.Name)));
                    else
                        run.RefuseLater(AvatarWearLocale.RefusedWhy(entry.Name, why), why);
                });
            if (loading == null)
                run.RefuseLater(InventoryScreenLocale.CouldNotLoad(entry.Name));
        });
    }

    private static bool Equip(AvatarEquipManager manager, Slot loaded, Run run)
    {
        if (manager.IsDestroyed || !manager.EquipAvatar(loaded, replaceCurrent: true))
            return false;
        Note(manager.EquippedAvatar ?? manager.CurrentAvatar.Target, run.Entry);
        ModelImportIndicator.Hide(run.Readout, SpawnLocale.Wearing, SpawnLocale.PutOn);
        run.TellLater(Step.Worn, InventoryScreenLocale.Wearing(run.Entry.Name));
        return true;
    }

    private static LocaleText? SealedBy(Persistence.DataTreeDictionary tree, World world)
    {
        string? account = InventorySync.Account;
        foreach (var owner in SealTree.OwnersIn(tree))
        {
            if (owner.Length > 0 && owner != account)
                return ProtectionLocale.TakenOffSealed(ItemSeals.NameOf(world, owner));
        }
        return null;
    }

    private static float3 InFront(World world)
    {
        var root = world.LocalUser?.Root;
        return root?.HeadSlot != null
            ? root.HeadPosition + root.HeadRotation * (float3.Backward * 1.0f)
            : new float3(0f, 1f, 0f);
    }

    // back to the built-in avatar. one saved in the inventory is removed, an unsaved one stays in the world
    public static void TakeOff(World ui, Action<Report> tell)
    {
        var world = FocusedWorld;
        var refused = RefusedHere(world);
        if (!refused.IsEmpty)
        {
            tell(new Report(Step.Refused, refused));
            return;
        }
        world!.RunSynchronously(() =>
        {
            var manager = ManagerIn(world);
            var avatar = WornIn(world);
            if (manager == null || manager.IsDestroyed || avatar == null)
                return;
            bool kept = WornAvatar(world) != null;
            manager.EquipDefaultAvatar();
            bool left = !kept || avatar.IsDestroyed || !avatar.MayDestroy();
            if (!left)
                avatar.Destroy();
            ui.RunSynchronously(() => tell(new Report(Step.Worn, left && !kept ? AvatarWearLocale.TakenOffStanding : AvatarWearLocale.TakenOff)));
        });
    }

    // an avatar that never came out of the inventory goes in the top folder, one of your own is saved over. a Market
    // copy stays as it came, the save goes beside it and the worn avatar follows the new item from then on
    public static void KeepWorn(World ui, Action<InventoryResult> done) => Keep(ui, WornIn(FocusedWorld), done);

    // the same for a standing avatar that came out of the inventory
    public static void Keep(World ui, Slot? avatar, Action<InventoryResult> done)
    {
        var world = avatar?.World;
        if (world == null || avatar == null || avatar.IsDestroyed)
        {
            done(InventoryResult.Failure(InventoryScreenLocale.NoAvatar.Resolve()));
            return;
        }
        world.RunSynchronously(() =>
        {
            if (avatar.IsDestroyed)
                return;
            var own = OwnItemOf(avatar);
            string name = own?.Name ?? avatar.Name;
            string folder = own?.Place.FolderId ?? Inventory.Root;
            Task<InventoryResult> saving;
            try
            {
                saving = own is { Market: false } mine ? Inventory.SaveItemAsync(avatar, mine.Name, mine.Place, null, mine.Id)
                    : own is { } copy ? Inventory.SaveItemAsync(avatar, copy.Name, copy.Place)
                    : Inventory.SaveItemAsync(avatar, avatar.Name, (string?)null);
            }
            catch (Exception)
            {
                saving = Task.FromResult(InventoryResult.Failure(InventoryScreenLocale.Failed.Resolve()));
            }
            _ = saving.ContinueWith(t =>
            {
                var result = t.Status == TaskStatus.RanToCompletion ? t.Result
                    : InventoryResult.Failure(InventoryScreenLocale.Failed.Resolve());
                if (result.Ok && own is not { Market: false })
                    NoteSaved(avatar, result.ItemId, name, folder);
                ui.RunSynchronously(() => done(result));
            });
        });
    }
}
