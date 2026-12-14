// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Runtime.CompilerServices;
using Lumora.Core.Management;
using Lumora.Nexus.Cloud.Cdn;

namespace Lumora.Core.WorldBrowsing;

// every joined session and every published world hosted here goes into the account's recents. a published world's
// entry also counts a visit on the server, which keeps the once a day and owner rules -xlinka
public static class WorldVisits
{
    private static readonly ConditionalWeakTable<World, object> Recorded = new();

    public static void Attach(Engine engine)
    {
        if (engine == null)
            return;
        if (engine.WorldLoadingService != null)
            engine.WorldLoadingService.OnLoadingComplete += OnJoined;
        if (engine.WorldManager != null)
            engine.WorldManager.WorldFocused += OnFocused;
        if (engine.CDNClient != null)
            engine.CDNClient.AccountIdentityChanged += WorldDirectory.OnAccountChanged;
    }

    private static void OnJoined(WorldLoadingOperation operation)
    {
        try
        {
            var world = operation?.World;
            if (world == null || world.IsDestroyed || !Mark(world))
                return;
            string? sessionId = world.SessionID?.Value;
            if (string.IsNullOrEmpty(sessionId) || sessionId == "Unknown")
                sessionId = null;
            var entry = sessionId == null ? null : WorldDirectory.Browser()?.GetSession(sessionId);
            string? worldId = Published(operation!.JoinedWorldId) ?? Published(world.Configuration?.PublishedFrom.Value) ?? Published(entry?.WorldId);
            string name = FirstOf(entry?.Name, operation.WorldName, world.Name);
            _ = WorldDirectory.RecordAsync(new RecentVisitDraft
            {
                WorldId = worldId,
                SessionId = sessionId,
                Name = name,
                HostName = entry?.HostUsername,
                HostUserId = string.IsNullOrEmpty(entry?.HostUserId) ? null : entry!.HostUserId,
            });
        }
        catch (Exception ex)
        {
            Logging.Logger.Warn($"WorldVisits: a join was not recorded - {ex.Message}");
        }
    }

    // hosting a published world, someone else's or one's own, is a place too
    private static void OnFocused(World world)
    {
        try
        {
            if (world == null || world.IsDestroyed || !world.IsAuthority || Published(world.PublishedWorldId) is not { } worldId || !Mark(world))
                return;
            var metadata = world.Session?.Metadata;
            _ = WorldDirectory.RecordAsync(new RecentVisitDraft
            {
                WorldId = worldId,
                SessionId = string.IsNullOrEmpty(metadata?.SessionId) ? null : metadata!.SessionId,
                Name = FirstOf(metadata?.Name, world.Name),
                HostName = metadata?.HostUsername,
                HostUserId = WorldDirectory.Client?.AccountUserId,
            });
        }
        catch (Exception ex)
        {
            Logging.Logger.Warn($"WorldVisits: a hosted world was not recorded - {ex.Message}");
        }
    }

    // once per world instance, a refocus is not a new visit
    private static bool Mark(World world)
    {
        lock (Recorded)
        {
            if (Recorded.TryGetValue(world, out _))
                return false;
            Recorded.Add(world, new object());
            return true;
        }
    }

    private static string? Published(string? id) => !string.IsNullOrEmpty(id) && id.StartsWith("W-", StringComparison.Ordinal) ? id : null;

    private static string FirstOf(params string?[] values)
    {
        foreach (var value in values)
        {
            if (!string.IsNullOrWhiteSpace(value))
                return value.Trim();
        }
        return string.Empty;
    }
}
