// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Concurrent;
using System.Net;
using System.Threading.Tasks;
using Lumora.Nexus.Cloud;
using Lumora.Nexus.Cloud.Cdn;

namespace Lumora.Core;

public static class PublishedWorldLookup
{
    public sealed class Answer
    {
        public PublishedWorldInfo? World { get; init; }
        // service refusal like "removed" or "age_not_verified", null when World is set
        public string? Code { get; init; }
        public bool Gone => Code is "removed" or "not-found";
        internal DateTime At { get; init; }
    }

    private static readonly ConcurrentDictionary<string, Answer> Answers = new(StringComparer.Ordinal);
    private static readonly ConcurrentDictionary<string, byte> Asking = new(StringComparer.Ordinal);
    private static readonly ConcurrentDictionary<string, DateTime> AskedAt = new(StringComparer.Ordinal);
    // inventory item id -> its published world id, null for none
    private static readonly ConcurrentDictionary<string, (string? WorldId, DateTime At)> Items = new(StringComparer.Ordinal);
    private static string? _account;

    public static readonly TimeSpan DefaultAge = TimeSpan.FromMinutes(2);

    // with the service down nothing lands and an orb reads this every frame
    private static readonly TimeSpan AskGap = TimeSpan.FromSeconds(30);

    public static Answer? Read(string worldId, TimeSpan? maxAge = null)
    {
        if (string.IsNullOrEmpty(worldId))
            return null;
        var client = Engine.Current?.CDNClient;
        string? account = client?.AccountUserId;
        ForgetOnSignInChange(account);
        Answers.TryGetValue(worldId, out var known);
        var now = DateTime.UtcNow;
        if ((known == null || now - known.At >= (maxAge ?? DefaultAge)) && client != null
            && (!AskedAt.TryGetValue(worldId, out var asked) || now - asked >= AskGap) && Asking.TryAdd(worldId, 0))
        {
            AskedAt[worldId] = now;
            _ = AskAsync(client, worldId);
        }
        return known;
    }

    private static void ForgetOnSignInChange(string? account)
    {
        if (string.Equals(account, _account, StringComparison.Ordinal))
            return;
        _account = account;
        Answers.Clear();
        AskedAt.Clear();
        Items.Clear();
    }

    public static bool TryReadItem(string itemId, out string? worldId)
    {
        worldId = null;
        if (string.IsNullOrEmpty(itemId))
            return false;
        var client = Engine.Current?.CDNClient;
        ForgetOnSignInChange(client?.AccountUserId);
        bool known = Items.TryGetValue(itemId, out var entry);
        var now = DateTime.UtcNow;
        string key = "item|" + itemId;
        if ((!known || now - entry.At >= DefaultAge) && client != null
            && (!AskedAt.TryGetValue(key, out var asked) || now - asked >= AskGap) && Asking.TryAdd(key, 0))
        {
            AskedAt[key] = now;
            _ = AskItemAsync(client, itemId, key);
        }
        worldId = known ? entry.WorldId : null;
        return known;
    }

    private static async Task AskItemAsync(LumoraClient client, string itemId, string key)
    {
        try
        {
            var read = await client.GetPublishedWorldsFromItem(itemId).ConfigureAwait(false);
            if (read.Success && read.Data != null)
            {
                string? id = read.Data.Items.Count > 0 ? read.Data.Items[0].Id : null;
                Items[itemId] = (id, DateTime.UtcNow);
                if (read.Data.Items.Count > 0)
                    Remember(read.Data.Items[0]);
            }
        }
        catch (Exception ex)
        {
            Logging.Logger.Warn($"Published world lookup by item failed: {ex.Message}");
        }
        finally
        {
            Asking.TryRemove(key, out _);
        }
    }

    public static void ForgetItem(string? itemId)
    {
        if (string.IsNullOrEmpty(itemId))
            return;
        Items.TryRemove(itemId!, out _);
        AskedAt.TryRemove("item|" + itemId, out _);
    }

    public static void Remember(PublishedWorldInfo? world)
    {
        if (world != null && !string.IsNullOrEmpty(world.Id))
            Answers[world.Id] = new Answer { World = world, At = DateTime.UtcNow };
    }

    public static void RememberGone(string worldId, string? code)
    {
        if (!string.IsNullOrEmpty(worldId))
            Answers[worldId] = new Answer { Code = code ?? "removed", At = DateTime.UtcNow };
    }

    public static void Forget(string? worldId)
    {
        if (string.IsNullOrEmpty(worldId))
            return;
        Answers.TryRemove(worldId!, out _);
        AskedAt.TryRemove(worldId!, out _);
    }

    private static async Task AskAsync(LumoraClient client, string worldId)
    {
        try
        {
            var read = await client.GetPublishedWorld(worldId).ConfigureAwait(false);
            if (read.Success && read.Data != null)
                Remember(read.Data);
            else if (read.Status is HttpStatusCode.Gone or HttpStatusCode.NotFound or HttpStatusCode.Forbidden)
                Answers[worldId] = new Answer { Code = read.Error ?? (read.Status == HttpStatusCode.Gone ? "removed" : "not-found"), At = DateTime.UtcNow };
        }
        catch (Exception ex)
        {
            Logging.Logger.Warn($"Published world lookup failed: {ex.Message}");
        }
        finally
        {
            Asking.TryRemove(worldId, out _);
        }
    }
}
