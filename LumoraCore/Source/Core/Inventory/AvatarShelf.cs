// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace Lumora.Core;

// every avatar the account can reach in one list. the service only lists a folder at a time so this walks them a
// few at once, and the first time round hands out what it has so far - xlinka
public static class AvatarShelf
{
    public enum Origin
    {
        Mine,
        Shared,
        Library,
        // a market trial, worn straight from the listing, never an inventory item
        Trial,
    }

    public enum Progress
    {
        SignedOut,
        Loading,
        Ready,
        Unreachable,
    }

    // By = who shares it, empty for an own one. Folder = the name of the folder it lies in, empty at the top. Ends = when
    // a trial runs out, null for anything else
    public readonly record struct Avatar(InventoryEntry Entry, Origin From, string By = "", string Folder = "", DateTime? Ends = null)
    {
        public string Id => Entry.Id;
        public string Name => Entry.Name;
    }

    public sealed class Reading
    {
        public static readonly Reading None = new(Progress.SignedOut, Array.Empty<Avatar>());

        private readonly Dictionary<string, int> _byId;

        public Progress State { get; }
        public IReadOnlyList<Avatar> All { get; }

        internal Reading(Progress state, IReadOnlyList<Avatar> all)
        {
            State = state;
            All = all;
            _byId = new Dictionary<string, int>(all.Count, StringComparer.Ordinal);
            for (int i = 0; i < all.Count; i++)
                _byId.TryAdd(all[i].Entry.Id, i);
        }

        public Avatar? Find(string? id) => id != null && _byId.TryGetValue(id, out int at) ? All[at] : null;

        public Avatar? FindTarget(string? ownerId, string targetId)
        {
            foreach (var avatar in All)
            {
                if (avatar.Entry.TargetId == targetId && SameOwner(avatar.Entry.TargetOwnerId, ownerId))
                    return avatar;
            }
            return null;
        }

        private static bool SameOwner(string? a, string? b)
            => string.Equals(string.IsNullOrEmpty(a) ? null : a, string.IsNullOrEmpty(b) ? null : b, StringComparison.Ordinal);
    }

    private static readonly TimeSpan Fresh = TimeSpan.FromSeconds(60);
    private static readonly TimeSpan Again = TimeSpan.FromSeconds(8);
    private const int Width = 4;

    private static readonly object Gate = new();
    private static Reading _reading = Reading.None;
    private static string? _account;
    private static long _revision = -1;
    private static DateTime _readAt;
    private static bool _running;
    private static bool _owed;
    private static int _run;

    // any thread
    public static event Action? Changed;

    public static Reading Current => Volatile.Read(ref _reading);

    // cheap to call while a list is on screen. starts a read when there is none yet or the last one is out of date
    public static void Want(bool now = false)
    {
        string? account = InventorySync.SignedIn ? InventorySync.Account : null;
        int run;
        bool told = false;
        lock (Gate)
        {
            if (account == null)
            {
                // signed in but not known by id yet reads as loading, not as signed out
                var state = InventorySync.SignedIn ? Progress.Loading : Progress.SignedOut;
                if (_account != null || _reading.State != state)
                {
                    _account = null;
                    _run++;
                    _running = false;
                    _revision = -1;
                    Volatile.Write(ref _reading, new Reading(state, Array.Empty<Avatar>()));
                    told = true;
                }
                run = 0;
            }
            else
            {
                bool other = account != _account;
                var age = DateTime.UtcNow - _readAt;
                bool due = other || now || InventorySync.Revision != _revision
                    || age > (_reading.State == Progress.Unreachable ? Again : Fresh);
                if (!due)
                    return;
                if (_running && !other)
                {
                    // asked for again while an older read still runs, so one more has to follow it
                    _owed |= now;
                    return;
                }
                _owed = false;
                if (other)
                {
                    _account = account;
                    Volatile.Write(ref _reading, new Reading(Progress.Loading, Array.Empty<Avatar>()));
                    told = true;
                }
                _running = true;
                _revision = InventorySync.Revision;
                run = ++_run;
            }
        }
        if (told)
            Changed?.Invoke();
        if (run != 0)
            _ = Task.Run(() => LookAsync(run));
    }

    private readonly record struct Folder(string? Owner, string Id, Origin From, string By, string Name);

    private static async Task LookAsync(int run)
    {
        var found = new List<Avatar>();
        bool rootFailed = false;
        bool missed = false;
        try
        {
            var seen = new HashSet<(string, string)>();
            var level = new List<Folder> { new(null, Inventory.Root, Origin.Mine, string.Empty, string.Empty) };
            seen.Add((string.Empty, Inventory.Root));
            bool first = Current.State == Progress.Loading;
            using var gate = new SemaphoreSlim(Width, Width);
            while (level.Count > 0)
            {
                var asked = new Task<InventoryListing>[level.Count];
                for (int i = 0; i < level.Count; i++)
                    asked[i] = ListAsync(level[i], gate);
                await Task.WhenAll(asked).ConfigureAwait(false);
                var next = new List<Folder>();
                for (int i = 0; i < level.Count; i++)
                {
                    var listing = asked[i].Result;
                    missed |= listing.Problem != null;
                    if (level[i].Id == Inventory.Root && level[i].Owner == null && listing.Problem != null)
                        rootFailed = true;
                    Take(level[i], listing, found, next, seen);
                }
                if (!Standing(run))
                    return;
                level = next;
                // only the first read publishes level by level, later ones publish once at the end
                if (first && level.Count > 0 && found.Count > 0)
                    Publish(run, new Reading(Progress.Loading, Sorted(found)), ended: false);
            }
        }
        catch (Exception ex)
        {
            Logging.Logger.Warn($"AvatarShelf: couldn't list the avatars: {ex.Message}");
            rootFailed = missed = true;
        }
        // a folder that failed to answer keeps the entries read from it before
        if (missed)
        {
            var ids = new HashSet<string>(StringComparer.Ordinal);
            foreach (var avatar in found)
                ids.Add(avatar.Id);
            foreach (var avatar in Current.All)
            {
                if (ids.Add(avatar.Id))
                    found.Add(avatar);
            }
        }
        Publish(run, new Reading(rootFailed ? Progress.Unreachable : Progress.Ready, Sorted(found)), ended: true);
    }

    private static async Task<InventoryListing> ListAsync(Folder folder, SemaphoreSlim gate)
    {
        await gate.WaitAsync().ConfigureAwait(false);
        try
        {
            return await Inventory.ListAsync(folder.Id, folder.Owner).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            return new InventoryListing { Problem = ex.Message };
        }
        finally
        {
            gate.Release();
        }
    }

    private static void Take(in Folder folder, InventoryListing listing, List<Avatar> found, List<Folder> next, HashSet<(string, string)> seen)
    {
        foreach (var entry in listing.Entries)
        {
            if (entry.LinkAccess == InventoryAccess.None || entry.Locked)
                continue;
            var from = entry.IsLibrary ? Origin.Library : folder.From == Origin.Mine && (entry.IsLink || Inventory.IsSharedFolder(entry)) ? Origin.Shared : folder.From;
            string by = entry.Link is { } link && !entry.IsLibrary ? link.SharedByName is { Length: > 0 } sharer ? sharer : link.OwnerName : folder.By;
            if (entry.IsAvatar)
                found.Add(new Avatar(entry, from, by, folder.Name));
            else if (entry.IsFolder && seen.Add((entry.TargetOwnerId ?? string.Empty, entry.TargetId)))
                next.Add(new Folder(entry.TargetOwnerId, entry.TargetId, from, by, entry.Name));
        }
    }

    private static IReadOnlyList<Avatar> Sorted(List<Avatar> found)
    {
        var sorted = found.ToArray();
        Array.Sort(sorted, (a, b) =>
        {
            int byTime = b.Entry.ModifiedUtc.CompareTo(a.Entry.ModifiedUtc);
            if (byTime != 0)
                return byTime;
            int byName = string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase);
            return byName != 0 ? byName : string.CompareOrdinal(a.Id, b.Id);
        });
        return sorted;
    }

    private static bool Standing(int run)
    {
        lock (Gate)
            return run == _run;
    }

    private static void Publish(int run, Reading reading, bool ended)
    {
        bool changed;
        lock (Gate)
        {
            if (run != _run)
                return;
            changed = reading.State != _reading.State || !Same(reading.All, _reading.All);
            if (changed)
                Volatile.Write(ref _reading, reading);
            if (ended)
            {
                _running = false;
                _readAt = _owed ? DateTime.MinValue : DateTime.UtcNow;
            }
        }
        if (changed)
            Changed?.Invoke();
    }

    private static bool Same(IReadOnlyList<Avatar> a, IReadOnlyList<Avatar> b)
    {
        if (a.Count != b.Count)
            return false;
        for (int i = 0; i < a.Count; i++)
        {
            var x = a[i].Entry;
            var y = b[i].Entry;
            if (a[i].From != b[i].From || a[i].By != b[i].By || a[i].Folder != b[i].Folder || x.Id != y.Id || x.Name != y.Name || x.Hash != y.Hash || x.ThumbnailHash != y.ThumbnailHash
                || x.FolderId != y.FolderId || x.ShareCount != y.ShareCount || x.IsPublic != y.IsPublic || x.ModifiedUtc != y.ModifiedUtc)
                return false;
        }
        return true;
    }
}
