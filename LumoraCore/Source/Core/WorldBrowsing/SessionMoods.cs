// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Collections.Generic;
using System.Linq;

namespace Lumora.Core.WorldBrowsing;

// up to three moods a host gives a session, session tags under TagPrefix -xlinka
public static class SessionMoods
{
    public const string TagPrefix = "mood:";
    public const int Max = 3;

    public static readonly IReadOnlyList<string> All = new[]
    {
        "calm", "lively", "chatty", "quiet", "newcomers", "creative", "competitive", "cosy", "silly", "focused",
    };

    public static string? Normalize(string? raw)
    {
        var id = raw?.Trim().ToLowerInvariant();
        return !string.IsNullOrEmpty(id) && All.Contains(id) ? id : null;
    }

    // known ones once each in the given order, at most Max
    public static List<string> Clean(IEnumerable<string?>? raw)
    {
        var moods = new List<string>(Max);
        if (raw == null)
            return moods;
        foreach (var entry in raw)
        {
            if (Normalize(entry) is not { } mood || moods.Contains(mood))
                continue;
            moods.Add(mood);
            if (moods.Count == Max)
                break;
        }
        return moods;
    }
}
