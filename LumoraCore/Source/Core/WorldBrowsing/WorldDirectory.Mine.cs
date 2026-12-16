// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Lumora.Nexus.Cloud.Cdn;

namespace Lumora.Core.WorldBrowsing;

// worlds the account published and worlds it only saved. nothing lists all saves in one go, the inventory
// answers one folder at a time, so they are walked once and kept until a save comes or goes - xlinka
public static partial class WorldDirectory
{
    private static readonly object SavesGate = new();
    private static IReadOnlyList<InventoryEntry> _saves = Array.Empty<InventoryEntry>();
    private static bool _savesRead;
    private static bool _savesFailed;
    private static Task? _savesReading;
    private static long _savesRevision = -1;
    private static DateTime _savesTriedAt = DateTime.MinValue;
    private static int _savesTicket;

    // includes worlds of the groups this account can edit in
    public static async Task<WorldPage> MineAsync(int page = 1, int pageSize = 24)
    {
        page = System.Math.Max(1, page);
        pageSize = System.Math.Clamp(pageSize, 1, MaxPageSize);
        var client = Client;
        if (client == null || !SignedIn)
            return WorldPage.Failed("signed-out", page, pageSize);
        try
        {
            var read = await client.GetMyPublishedWorlds(page, pageSize, groups: true).ConfigureAwait(false);
            if (read.Failed || read.Data == null)
                return WorldPage.Failed(CodeOf(read), page, pageSize);
            RememberAll(read.Data.Items);
            return new WorldPage { Items = read.Data.Items, Total = read.Data.Total, Page = read.Data.Page, PageSize = read.Data.PageSize };
        }
        catch (Exception ex)
        {
            Logging.Logger.Warn($"WorldDirectory: reading this account's worlds failed - {ex.Message}");
            return WorldPage.Failed("unreachable", page, pageSize);
        }
    }

    // world saves in the account's own inventory, newest first. grows folder by folder while SavesReading
    public static IReadOnlyList<InventoryEntry> Saves => _saves;

    public static bool SavesReading => _savesReading != null;
    public static bool SavesRead => _savesRead;
    public static bool SavesFailed => _savesFailed;

    internal static bool ListsRead => _listsLoaded;
    internal static bool ListsFailed => !_listsLoaded && _listsLoading is not { IsCompleted: false } && _listsTriedAt != DateTime.MinValue;
    internal static bool RecentsRead => _recentsLoaded;
    internal static bool RecentsFailed => !_recentsLoaded && _recentsLoading is not { IsCompleted: false } && _recentsTriedAt != DateTime.MinValue;
    internal static bool SessionsAnswered => Browser()?.DirectoryAnswered == true;

    public static void EnsureSaves()
    {
        if (!SignedIn || !Inventory.IsSignedIn)
            return;
        long revision = InventorySync.Revision;
        lock (SavesGate)
        {
            if (_savesReading != null || (_savesRead && revision == _savesRevision))
                return;
            if (_savesFailed && DateTime.UtcNow - _savesTriedAt < ListRetry)
                return;
            _savesTriedAt = DateTime.UtcNow;
            _savesReading = ReadSavesAsync(revision, ++_savesTicket);
        }
    }

    private static async Task ReadSavesAsync(long revision, int ticket)
    {
        var found = new List<InventoryEntry>();
        bool failed = false;
        try
        {
            await Task.Yield();
            var folders = new Queue<string>();
            var seen = new HashSet<string>(StringComparer.Ordinal) { Inventory.Root };
            folders.Enqueue(Inventory.Root);
            while (folders.Count > 0)
            {
                var listing = await Inventory.ListAsync(folders.Dequeue()).ConfigureAwait(false);
                if (listing.Problem != null)
                    failed = true;
                bool more = false;
                foreach (var entry in listing.Entries)
                {
                    // links point at another account's item and the library is shared, neither is a save of this account
                    if (entry.IsLink || entry.IsLibrary)
                        continue;
                    if (entry.IsFolder)
                    {
                        if (entry.ChildCount > 0 && seen.Add(entry.Id))
                            folders.Enqueue(entry.Id);
                    }
                    else if (entry.Kind == InventoryEntryKind.World)
                    {
                        found.Add(entry);
                        more = true;
                    }
                }
                if (more && folders.Count > 0 && !Keep(found, ticket))
                    return;
            }
        }
        catch (Exception ex)
        {
            failed = true;
            Logging.Logger.Warn($"WorldDirectory: reading saved worlds failed - {ex.Message}");
        }
        finally
        {
            lock (SavesGate)
            {
                if (ticket == _savesTicket)
                {
                    _savesReading = null;
                    _savesFailed = failed;
                    _savesRead = !failed;
                    _savesRevision = revision;
                }
            }
            Keep(found, ticket);
        }
    }

    private static bool Keep(List<InventoryEntry> found, int ticket)
    {
        var sorted = new List<InventoryEntry>(found);
        sorted.Sort(static (a, b) => b.ModifiedUtc.CompareTo(a.ModifiedUtc));
        lock (SavesGate)
        {
            if (ticket != _savesTicket)
                return false;
            _saves = sorted;
        }
        Bump();
        return true;
    }

    private static void ForgetSaves()
    {
        lock (SavesGate)
        {
            _savesTicket++;
            _savesReading = null;
            _saves = Array.Empty<InventoryEntry>();
            _savesRead = false;
            _savesFailed = false;
            _savesRevision = -1;
            _savesTriedAt = DateTime.MinValue;
        }
    }
}
