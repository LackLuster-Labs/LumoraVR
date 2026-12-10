// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Collections.Generic;
using System.Linq;

namespace Lumora.Core.WorldBrowsing;

// content labels a creator picks when publishing, shown as chips next to 18+. never hide a world by themselves, a
// person can filter them out of a search. they ride in the world's search tags under TagPrefix -xlinka
public static class WorldLabels
{
    public const string TagPrefix = "label:";

    public static readonly IReadOnlyList<string> All = new[] { "flashing", "loud", "scary", "violence", "motion", "language" };

    public static string? Normalize(string? raw)
    {
        var id = raw?.Trim().ToLowerInvariant();
        return !string.IsNullOrEmpty(id) && All.Contains(id) ? id : null;
    }

    public static List<string> Clean(IEnumerable<string?>? raw)
    {
        var labels = new List<string>();
        if (raw == null)
            return labels;
        foreach (var entry in raw)
        {
            if (Normalize(entry) is { } label && !labels.Contains(label))
                labels.Add(label);
        }
        return labels;
    }

    public static string Tag(string label) => TagPrefix + label;
}
