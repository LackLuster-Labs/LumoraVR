// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;

namespace Lumora.Nexus.Cloud.Cdn;

// titles an admin hands out. a tag each and nothing more, the powers stay with the staff ranks
// ids as the service keeps them, listed in the order a plate shows them -xlinka
public static class StaffTitles
{
    public static readonly string[] Order = { "adm", "dev", "cm", "qa", "smod", "mod", "jmod", "ctr" };

    // past this the tags would run wider than most plates
    public const int Most = 3;

    public static bool IsKnown(string? id) => id != null && Array.IndexOf(Order, id) >= 0;

    // known ids only, each once, in plate order. qa = a card from before titles, which only knew that one
    public static string Join(IEnumerable<string>? ids, bool qa = false)
    {
        var have = new HashSet<string>(StringComparer.Ordinal);
        if (ids != null)
        {
            foreach (var id in ids)
            {
                if (!string.IsNullOrWhiteSpace(id))
                    have.Add(id.Trim().ToLowerInvariant());
            }
        }
        if (qa)
            have.Add("qa");
        var kept = new List<string>(Most);
        foreach (var id in Order)
        {
            if (have.Contains(id) && kept.Count < Most)
                kept.Add(id);
        }
        return string.Join(',', kept);
    }

    public static string[] Split(string? joined)
        => string.IsNullOrEmpty(joined) ? Array.Empty<string>() : joined.Split(',', StringSplitOptions.RemoveEmptyEntries);

    public static string? First(string? joined) => Split(joined) is { Length: > 0 } ids ? ids[0] : null;

    public static string? Second(string? joined) => Split(joined) is { Length: > 1 } ids ? ids[1] : null;
}
