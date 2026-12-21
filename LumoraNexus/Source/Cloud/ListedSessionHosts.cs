// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;

namespace Lumora.Nexus.Cloud;

// Verify joined hosts against account identities supplied by the directory, preventing a relay from substituting itself. Guest and edge listings have no provable account and are excluded. - xlinka
public static class ListedSessionHosts
{
    private static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(10);
    private const int MaxRows = 4096;
    private static readonly object Gate = new();
    private static readonly Dictionary<string, (string Host, DateTime Seen)> Rows = new(StringComparer.OrdinalIgnoreCase);

    public static void Note(SessionListingDto? listing)
    {
        if (listing == null || string.IsNullOrEmpty(listing.SessionId))
            return;
        var host = listing.HostUserId ?? "";
        var now = DateTime.UtcNow;
        lock (Gate)
        {
            // a server lists under its own S- identity from its host token, it's as provable as an account - xlinka
            if (!(host.StartsWith("U-", StringComparison.Ordinal) || host.StartsWith("S-", StringComparison.Ordinal)) || host.Length > 128)
            {
                Rows.Remove(listing.SessionId);
                return;
            }
            if (Rows.Count >= MaxRows && !Rows.ContainsKey(listing.SessionId))
                Prune(now);
            if (Rows.Count < MaxRows)
                Rows[listing.SessionId] = (host, now);
        }
    }

    public static void Note(IEnumerable<SessionListingDto>? listings)
    {
        if (listings == null)
            return;
        foreach (var listing in listings)
            Note(listing);
    }

    // null when the directory hasnt listed it lately or a guest hosts it
    public static string? HostOf(string? sessionId)
    {
        if (string.IsNullOrEmpty(sessionId))
            return null;
        lock (Gate)
        {
            if (!Rows.TryGetValue(sessionId, out var row))
                return null;
            if (DateTime.UtcNow - row.Seen > Lifetime)
            {
                Rows.Remove(sessionId);
                return null;
            }
            return row.Host;
        }
    }

    private static void Prune(DateTime now)
    {
        var stale = new List<string>();
        foreach (var (id, row) in Rows)
        {
            if (now - row.Seen > Lifetime)
                stale.Add(id);
        }
        foreach (var id in stale)
            Rows.Remove(id);
    }
}
