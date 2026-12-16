// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Lumora.Nexus.Cloud.Cdn;

namespace Lumora.Core.WorldBrowsing;

// the account's saved lists live on the server and follow the account, this keeps the last answer so shelves draw
// at once. every change goes to the server first and the cache takes the server's reply -xlinka
public static partial class WorldDirectory
{
    private static readonly TimeSpan ListRetry = TimeSpan.FromSeconds(30);
    private static readonly object ListGate = new();
    private static IReadOnlyList<SavedWorldList> _lists = Array.Empty<SavedWorldList>();
    private static bool _listsLoaded;
    private static Task? _listsLoading;
    private static DateTime _listsTriedAt = DateTime.MinValue;

    public static IReadOnlyList<SavedWorldList> Lists
    {
        get
        {
            EnsureLists();
            return _lists;
        }
    }

    public static bool IsSaved(string worldId)
    {
        if (string.IsNullOrEmpty(worldId))
            return false;
        foreach (var list in Lists)
        {
            if (list.WorldIds.Contains(worldId))
                return true;
        }
        return false;
    }

    public static IReadOnlyList<SavedWorldList> ListsHolding(string worldId)
        => string.IsNullOrEmpty(worldId) ? Array.Empty<SavedWorldList>() : Lists.Where(l => l.WorldIds.Contains(worldId)).ToList();

    public static async Task<ListAnswer> CreateListAsync(string name)
    {
        var clean = CleanListName(name);
        if (clean == null)
            return new ListAnswer(null, "bad-name");
        return await ListCallAsync(client => client.CreateWorldList(clean)).ConfigureAwait(false);
    }

    public static async Task<ListAnswer> RenameListAsync(string listId, string name)
    {
        var clean = CleanListName(name);
        if (clean == null)
            return new ListAnswer(null, "bad-name");
        return await ListCallAsync(client => client.RenameWorldList(listId, clean)).ConfigureAwait(false);
    }

    public static async Task<ListAnswer> DeleteListAsync(string listId)
    {
        var client = Client;
        if (client == null || !SignedIn)
            return new ListAnswer(null, "signed-out");
        try
        {
            var read = await client.DeleteWorldList(listId).ConfigureAwait(false);
            if (read.Failed)
                return new ListAnswer(null, CodeOf(read));
            lock (ListGate)
                _lists = _lists.Where(l => l.Id != listId).ToList();
            Bump();
            return new ListAnswer(null, null);
        }
        catch (Exception ex)
        {
            Logging.Logger.Warn($"WorldDirectory: deleting a list failed - {ex.Message}");
            return new ListAnswer(null, "unreachable");
        }
    }

    public static Task<ListAnswer> SaveAsync(string listId, string worldId) => ListCallAsync(client => client.AddToWorldList(listId, worldId));

    public static Task<ListAnswer> UnsaveAsync(string listId, string worldId) => ListCallAsync(client => client.RemoveFromWorldList(listId, worldId));

    public static async Task<WorldPage> ListWorldsAsync(string listId, int page = 1, int pageSize = 24)
    {
        page = System.Math.Max(1, page);
        pageSize = System.Math.Clamp(pageSize, 1, MaxPageSize);
        var client = Client;
        if (client == null || !SignedIn)
            return WorldPage.Failed("signed-out", page, pageSize);
        try
        {
            var read = await client.GetWorldListWorlds(listId, page, pageSize).ConfigureAwait(false);
            if (read.Failed || read.Data == null)
                return WorldPage.Failed(CodeOf(read), page, pageSize);
            RememberAll(read.Data.Items);
            return new WorldPage
            {
                Items = read.Data.Items,
                Total = read.Data.Total,
                Page = read.Data.Page,
                PageSize = read.Data.PageSize,
                Unavailable = read.Data.Unavailable,
            };
        }
        catch (Exception ex)
        {
            Logging.Logger.Warn($"WorldDirectory: reading a list failed - {ex.Message}");
            return WorldPage.Failed("unreachable", page, pageSize);
        }
    }

    private static string? CleanListName(string? name)
    {
        var clean = name?.Trim();
        return string.IsNullOrEmpty(clean) || clean.Length > SavedWorldList.NameLimit ? null : clean;
    }

    // one list back from the server replaces its cached copy, a new one goes first
    private static async Task<ListAnswer> ListCallAsync(Func<LumoraClient, Task<ApiResponse<WorldListInfo>>> call)
    {
        var client = Client;
        if (client == null || !SignedIn)
            return new ListAnswer(null, "signed-out");
        try
        {
            var read = await call(client).ConfigureAwait(false);
            if (read.Failed || read.Data == null)
                return new ListAnswer(null, CodeOf(read));
            var list = ToList(read.Data);
            lock (ListGate)
            {
                var kept = _lists.Where(l => l.Id != list.Id).ToList();
                kept.Insert(0, list);
                _lists = kept;
            }
            Bump();
            return new ListAnswer(list, null);
        }
        catch (Exception ex)
        {
            Logging.Logger.Warn($"WorldDirectory: list change failed - {ex.Message}");
            return new ListAnswer(null, "unreachable");
        }
    }

    private static void EnsureLists()
    {
        if (_listsLoaded || !SignedIn)
            return;
        lock (ListGate)
        {
            // a read with no network is done before _listsLoading is even assigned, so a finished task counts as none
            if (_listsLoading is { IsCompleted: false } || DateTime.UtcNow - _listsTriedAt < ListRetry)
                return;
            _listsTriedAt = DateTime.UtcNow;
            _listsLoading = LoadListsAsync();
        }
    }

    private static async Task LoadListsAsync()
    {
        try
        {
            var client = Client;
            string? account = client?.AccountUserId;
            if (client == null || string.IsNullOrEmpty(account))
                return;
            var read = await client.GetWorldLists().ConfigureAwait(false);
            if (read.Failed || read.Data == null || !string.Equals(account, Client?.AccountUserId, StringComparison.Ordinal))
                return;
            var lists = read.Data.Lists.Select(ToList).OrderByDescending(l => l.UpdatedAt).ToList();
            lock (ListGate)
            {
                _lists = lists;
                _listsLoaded = true;
            }
            Bump();
        }
        catch (Exception ex)
        {
            Logging.Logger.Warn($"WorldDirectory: reading saved lists failed - {ex.Message}");
        }
        finally
        {
            lock (ListGate)
                _listsLoading = null;
        }
    }

    private static void ForgetLists()
    {
        lock (ListGate)
        {
            _lists = Array.Empty<SavedWorldList>();
            _listsLoaded = false;
            _listsTriedAt = DateTime.MinValue;
        }
    }

    private static SavedWorldList ToList(WorldListInfo info) => new()
    {
        Id = info.Id,
        Name = info.Name,
        Count = info.Count,
        WorldIds = info.WorldIds.ToList(),
        UpdatedAt = info.UpdatedAt,
    };
}
