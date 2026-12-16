// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Lumora.Nexus.Cloud.Cdn;

namespace Lumora.Core.WorldBrowsing;

// the last places the account was, kept by the server. WorldVisits records them, the browsers only read -xlinka
public static partial class WorldDirectory
{
    public const int RecentLimit = 50;
    private static readonly object RecentGate = new();
    private static IReadOnlyList<RecentVisit> _recents = Array.Empty<RecentVisit>();
    private static bool _recentsLoaded;
    private static Task? _recentsLoading;
    private static DateTime _recentsTriedAt = DateTime.MinValue;

    public static IReadOnlyList<RecentVisit> Recents
    {
        get
        {
            EnsureRecents();
            return _recents;
        }
    }

    // the session when it still runs and this account may see it, else null and the world is the way back
    public static Task<LiveSession?> RejoinTargetAsync(RecentVisit visit)
        => visit == null || string.IsNullOrEmpty(visit.SessionId) ? Task.FromResult<LiveSession?>(null) : FindSessionAsync(visit.SessionId!);

    public static async Task ForgetRecentAsync(string key)
    {
        var client = Client;
        if (client == null || !SignedIn || string.IsNullOrEmpty(key))
            return;
        try
        {
            var read = await client.ForgetRecentVisit(key).ConfigureAwait(false);
            if (read.Failed)
                return;
            lock (RecentGate)
                _recents = _recents.Where(r => r.Key != key).ToList();
            Bump();
        }
        catch (Exception ex)
        {
            Logging.Logger.Warn($"WorldDirectory: forgetting a visit failed - {ex.Message}");
        }
    }

    public static async Task ClearRecentsAsync()
    {
        var client = Client;
        if (client == null || !SignedIn)
            return;
        try
        {
            var read = await client.ClearRecentVisits().ConfigureAwait(false);
            if (read.Failed)
                return;
            lock (RecentGate)
                _recents = Array.Empty<RecentVisit>();
            Bump();
        }
        catch (Exception ex)
        {
            Logging.Logger.Warn($"WorldDirectory: clearing visits failed - {ex.Message}");
        }
    }

    internal static async Task RecordAsync(RecentVisitDraft draft)
    {
        var client = Client;
        if (client == null || !SignedIn || draft == null || (string.IsNullOrEmpty(draft.WorldId) && string.IsNullOrEmpty(draft.SessionId)))
            return;
        try
        {
            var read = await client.RecordRecentVisit(draft).ConfigureAwait(false);
            if (read.Failed || read.Data?.Entry == null)
            {
                if (read.Failed)
                    Logging.Logger.Debug($"WorldDirectory: visit not recorded ({CodeOf(read)})");
                return;
            }
            var visit = ToVisit(read.Data.Entry);
            lock (RecentGate)
            {
                var kept = _recents.Where(r => r.Key != visit.Key).ToList();
                kept.Insert(0, visit);
                if (kept.Count > RecentLimit)
                    kept.RemoveRange(RecentLimit, kept.Count - RecentLimit);
                _recents = kept;
            }
            Remember(visit.World);
            Bump();
        }
        catch (Exception ex)
        {
            Logging.Logger.Warn($"WorldDirectory: recording a visit failed - {ex.Message}");
        }
    }

    private static void EnsureRecents()
    {
        if (_recentsLoaded || !SignedIn)
            return;
        lock (RecentGate)
        {
            if (_recentsLoading is { IsCompleted: false } || DateTime.UtcNow - _recentsTriedAt < ListRetry)
                return;
            _recentsTriedAt = DateTime.UtcNow;
            _recentsLoading = LoadRecentsAsync();
        }
    }

    private static async Task LoadRecentsAsync()
    {
        try
        {
            var client = Client;
            string? account = client?.AccountUserId;
            if (client == null || string.IsNullOrEmpty(account))
                return;
            var read = await client.GetRecentVisits().ConfigureAwait(false);
            if (read.Failed || read.Data == null || !string.Equals(account, Client?.AccountUserId, StringComparison.Ordinal))
                return;
            var visits = read.Data.Items.Select(ToVisit).ToList();
            lock (RecentGate)
            {
                _recents = visits;
                _recentsLoaded = true;
            }
            foreach (var visit in visits)
                Remember(visit.World);
            Bump();
        }
        catch (Exception ex)
        {
            Logging.Logger.Warn($"WorldDirectory: reading visits failed - {ex.Message}");
        }
        finally
        {
            lock (RecentGate)
                _recentsLoading = null;
        }
    }

    private static void ForgetRecents()
    {
        lock (RecentGate)
        {
            _recents = Array.Empty<RecentVisit>();
            _recentsLoaded = false;
            _recentsTriedAt = DateTime.MinValue;
        }
    }

    private static RecentVisit ToVisit(RecentVisitInfo info) => new()
    {
        Key = info.Key,
        WorldId = info.WorldId,
        SessionId = info.SessionId,
        Name = info.Name,
        HostName = info.HostName,
        HostUserId = info.HostUserId,
        ThumbnailHash = info.ThumbnailHash ?? info.World?.ThumbnailHash,
        VisitedAt = info.VisitedAt,
        World = info.World,
    };
}
