// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Threading.Tasks;
using Lumora.Core.Components.Avatar;
using Lumora.Core.Components.UI;
using Lumora.Core.Localization;
using Lumora.Nexus.Cloud.Cdn;
using LumoraLogger = Lumora.Core.Logging.Logger;

namespace Lumora.Core;

// trying a paid avatar on. it comes straight from the listing onto the wearer, never into the inventory and never
// standing in the world: taking it off destroys it and when the trial runs out the wearer goes back to what they wore
// before. saving, packaging and changing it are refused by its seal, see ItemSeals.Licensed -xlinka
public static class MarketTrial
{
    // Picture = the listing's picture hash, for the avatar lists
    public sealed record Worn(string Listing, string Name, DateTime EndsAt, string? Picture = null);

    private sealed record Tracked(Slot Slot, AvatarEquipManager Manager, Worn Info, InventoryEntry? Previous);

    private sealed class Watch
    {
        public readonly List<Tracked> Trials = new();
        public double Next;
    }

    // seconds between looks, a trial runs for days
    private const double Interval = 0.5;
    // comes off this much before the end, while the licence still lets the wearer change it, and clocks a few seconds
    // apart don't leave the authority taking it off first
    private const double EndEarly = 10.0;
    private const string EntryPrefix = "market-trial:";

    private static readonly ConditionalWeakTable<World, Watch> Watches = new();
    // trials put on from this machine that still run, worn or not. the licence list has no names, so one from another
    // machine only turns up here once it went on again
    private static readonly Dictionary<string, Worn> Running = new(StringComparer.Ordinal);

    // world thread. Expired false = taken off or swapped for another avatar
    public static event Action<World, Worn, bool>? Ended;

    // any thread, soonest to run out first
    public static IReadOnlyList<Worn> Live()
    {
        var until = DateTime.UtcNow.AddSeconds(EndEarly);
        var live = new List<Worn>();
        lock (Running)
        {
            foreach (var trial in Running.Values)
            {
                if (trial.EndsAt > until)
                    live.Add(trial);
            }
        }
        live.Sort((a, b) => a.EndsAt.CompareTo(b.EndsAt));
        return live;
    }

    // off before it runs out, the same swap back as the end. any thread, false when no trial was worn there
    public static bool TakeOff(World? world)
    {
        if (world == null || world.IsDestroyed || WornIn(world) == null)
            return false;
        world.RunSynchronously(() =>
        {
            if (world.IsDestroyed || !Watches.TryGetValue(world, out var watch))
                return;
            for (int i = watch.Trials.Count - 1; i >= 0; i--)
            {
                var trial = watch.Trials[i];
                if (!IsWorn(trial))
                    continue;
                watch.Trials.RemoveAt(i);
                SwapBack(world, trial, expired: false);
                return;
            }
        });
        return true;
    }

    // the trial worn in world right now, null for none
    public static Worn? WornIn(World? world)
    {
        if (world == null || !Watches.TryGetValue(world, out var watch))
            return null;
        foreach (var trial in watch.Trials)
        {
            if (IsWorn(trial))
                return trial.Info;
        }
        return null;
    }

    public static bool IsTrial(Slot? slot)
    {
        if (slot?.World is not { } world || !Watches.TryGetValue(world, out var watch))
            return false;
        foreach (var trial in watch.Trials)
        {
            if (ReferenceEquals(trial.Slot, slot))
                return true;
        }
        return false;
    }

    // the one trial this account gets of the listing, put on in the focused world. ui = the world of the screen asking,
    // every report comes on its update
    public static void Start(World ui, string listingId, string name, Action<AvatarWear.Report> tell, string? picture = null)
    {
        void Tell(AvatarWear.Step step, LocaleText words) => ui.RunSynchronously(() => tell(new AvatarWear.Report(step, words)));
        tell(new AvatarWear.Report(AvatarWear.Step.Fetching, InventoryScreenLocale.Fetching(name)));
        _ = Task.Run(async () =>
        {
            var client = Engine.Current?.CDNClient;
            if (client is not { IsAuthenticated: true })
            {
                Tell(AvatarWear.Step.Refused, MarketCoreLocale.SignIn);
                return;
            }
            var grant = await client.StartMarketTrial(listingId).ConfigureAwait(false);
            if (grant is not { Success: true, Data: { } trial } || string.IsNullOrEmpty(trial.ItemHash))
            {
                LumoraLogger.Log($"Market: no trial of {listingId} ({(int)grant.Status} {grant.Error}): {grant.Message}");
                Tell(AvatarWear.Step.Refused, MarketCoreLocale.Refusal(grant));
                return;
            }
            MarketLicences.Noted(new MarketLicenceInfo
            {
                Listing = listingId, Kind = MarketLicenceKinds.Trial, Version = trial.Version, GotAt = DateTime.UtcNow, EndsAt = trial.EndsAt,
            });
            await PutOnAsync(ui, listingId, name, trial.ItemHash, trial.EndsAt, picture, tell).ConfigureAwait(false);
        });
    }

    // a trial still running, put on again
    public static void WearAgain(World ui, string listingId, string name, Action<AvatarWear.Report> tell, string? picture = null)
    {
        void Tell(AvatarWear.Step step, LocaleText words) => ui.RunSynchronously(() => tell(new AvatarWear.Report(step, words)));
        DateTime? endsAt = null;
        foreach (var licence in MarketLicences.Mine())
        {
            if (licence.Listing == listingId && licence.Kind == MarketLicenceKinds.Trial && licence.EndsAt > DateTime.UtcNow.AddSeconds(EndEarly))
                endsAt = licence.EndsAt;
        }
        if (endsAt == null)
        {
            tell(new AvatarWear.Report(AvatarWear.Step.Refused, MarketCoreLocale.TrialEnded(name)));
            return;
        }
        tell(new AvatarWear.Report(AvatarWear.Step.Fetching, InventoryScreenLocale.Fetching(name)));
        _ = Task.Run(async () =>
        {
            var client = Engine.Current?.CDNClient;
            if (client is not { IsAuthenticated: true })
            {
                Tell(AvatarWear.Step.Refused, MarketCoreLocale.SignIn);
                return;
            }
            var record = await client.GetMarketItemRecord(listingId).ConfigureAwait(false);
            if (record is not { Success: true, Data: { ItemHash.Length: > 0 } item })
            {
                Tell(AvatarWear.Step.Refused, MarketCoreLocale.Refusal(record));
                return;
            }
            await PutOnAsync(ui, listingId, name, item.ItemHash, endsAt.Value, picture, tell).ConfigureAwait(false);
        });
    }

    private static async Task PutOnAsync(World ui, string listingId, string name, string itemHash, DateTime endsAt, string? picture,
        Action<AvatarWear.Report> tell)
    {
        void Tell(AvatarWear.Step step, LocaleText words) => ui.RunSynchronously(() => tell(new AvatarWear.Report(step, words)));
        // fetched by its hash like any saved item, under an id no inventory row ever has
        var entry = new InventoryEntry(EntryPrefix + listingId, name, InventoryEntryKind.Item, DateTime.UtcNow, 0, 0, Inventory.AvatarKind,
            itemHash, null, Inventory.Root, null);
        var (path, problem) = await Inventory.FetchToCacheAsync(entry).ConfigureAwait(false);
        if (path == null)
        {
            Tell(AvatarWear.Step.Refused, problem != null ? LocaleText.Plain(problem) : InventoryScreenLocale.DownloadFailed);
            return;
        }
        Persistence.DataTreeDictionary? tree;
        try
        {
            tree = Inventory.ReadItem(path);
        }
        catch (Exception ex)
        {
            LumoraLogger.Warn($"Market: the trial of {listingId} didn't read: {ex.Message}");
            tree = null;
        }
        var world = AvatarWear.FocusedWorld;
        var refused = AvatarWear.RefusedHere(world);
        if (tree == null || world == null || !refused.IsEmpty)
        {
            Tell(AvatarWear.Step.Refused, tree == null ? AvatarWearLocale.Broken : refused.IsEmpty ? AvatarWearLocale.NoWorld : refused);
            return;
        }
        Tell(AvatarWear.Step.PuttingOn, AvatarWearLocale.PuttingOn(name));
        world.RunSynchronously(() =>
        {
            var manager = world.LocalUser?.Root?.GetRegisteredComponent<AvatarEquipManager>();
            if (manager == null || manager.IsDestroyed || world.IsDestroyed)
            {
                Tell(AvatarWear.Step.Refused, InventoryScreenLocale.NothingToWear);
                return;
            }
            var previous = AvatarWear.WornAvatar(world)?.Entry;
            // under the wearer's own root whatever the world allows to spawn, a trial never stands in the world
            var loading = manager.LoadToWear(tree, name, loaded =>
            {
                if (loaded == null)
                {
                    Tell(AvatarWear.Step.Refused, InventoryScreenLocale.CouldNotLoad(name));
                    return;
                }
                if (manager.IsDestroyed || !manager.EquipAvatar(loaded, replaceCurrent: true))
                {
                    Drop(world, loaded);
                    Tell(AvatarWear.Step.Refused, InventoryScreenLocale.WouldNotGoOn(name));
                    return;
                }
                var worn = manager.EquippedAvatar ?? manager.CurrentAvatar.Target;
                if (worn == null || worn.IsDestroyed)
                {
                    Tell(AvatarWear.Step.Refused, InventoryScreenLocale.WouldNotGoOn(name));
                    return;
                }
                Track(world, new Tracked(worn, manager, new Worn(listingId, name, endsAt, picture), previous));
                LumoraLogger.Log($"Market: trying on {listingId} until {endsAt:u}");
                Tell(AvatarWear.Step.Worn, InventoryScreenLocale.Wearing(name));
            });
            if (loading == null)
                Tell(AvatarWear.Step.Refused, InventoryScreenLocale.CouldNotLoad(name));
        });
    }

    // WATCHING

    private static void Track(World world, Tracked trial)
    {
        var watch = Watches.GetValue(world, w =>
        {
            var made = new Watch();
            w.AddFramePass(() => Look(w, made));
            return made;
        });
        watch.Trials.Add(trial);
        lock (Running)
            Running[trial.Info.Listing] = trial.Info;
    }

    private static bool IsWorn(Tracked trial)
        => !trial.Slot.IsDestroyed && !trial.Manager.IsDestroyed
           && ReferenceEquals(trial.Manager.EquippedAvatar ?? trial.Manager.CurrentAvatar.Target, trial.Slot);

    private static void Look(World world, Watch watch)
    {
        if (watch.Trials.Count == 0 || world.IsDestroyed)
            return;
        double now = world.TotalTime;
        if (now < watch.Next)
            return;
        watch.Next = now + Interval;
        var utc = DateTime.UtcNow;
        for (int i = watch.Trials.Count - 1; i >= 0; i--)
        {
            var trial = watch.Trials[i];
            bool runOut = utc >= trial.Info.EndsAt.AddSeconds(-EndEarly);
            if (trial.Slot.IsDestroyed)
            {
                watch.Trials.RemoveAt(i);
                Finish(world, trial, runOut);
                continue;
            }
            if (!IsWorn(trial))
            {
                watch.Trials.RemoveAt(i);
                Drop(world, trial.Slot);
                Finish(world, trial, runOut);
                continue;
            }
            if (!runOut)
                continue;
            watch.Trials.RemoveAt(i);
            SwapBack(world, trial, expired: true);
        }
    }

    // run out or taken off, the trial goes and the wearer goes back to what they had on. world thread, already off the
    // watch list
    private static void SwapBack(World world, Tracked trial, bool expired)
    {
        try
        {
            trial.Manager.EquipDefaultAvatar();
        }
        catch (Exception ex)
        {
            LumoraLogger.Warn($"Market: the trial of {trial.Info.Listing} wouldn't come off: {ex.Message}");
        }
        Drop(world, trial.Slot);
        Finish(world, trial, expired);
        // the old avatar goes back on where it can, a background world keeps the plain look
        if (trial.Previous is { } previous && ReferenceEquals(AvatarWear.FocusedWorld, world))
            AvatarWear.Start(world, previous, _ => { });
    }

    // a run out trial is no longer this account's to delete through the gate, its own wearer's machine still clears it
    private static void Drop(World world, Slot slot)
    {
        if (slot.IsDestroyed)
            return;
        try
        {
            using (world.DataModelPermissions?.EnterSystemBypass())
                slot.Destroy();
        }
        catch (Exception ex)
        {
            LumoraLogger.Warn($"Market: a trial avatar couldn't be cleared: {ex.Message}");
        }
    }

    private static void Finish(World world, Tracked trial, bool expired)
    {
        LumoraLogger.Log($"Market: trial of {trial.Info.Listing} {(expired ? "ran out" : "came off")}");
        if (expired)
        {
            lock (Running)
                Running.Remove(trial.Info.Listing);
        }
        try
        {
            Ended?.Invoke(world, trial.Info, expired);
        }
        catch (Exception ex)
        {
            LumoraLogger.Warn($"Market: a trial listener failed: {ex.Message}");
        }
    }
}
