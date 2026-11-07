// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Linq;

namespace Lumora.Nexus.Cloud;

// the service decides, this only stops a listing or publish sending what it would refuse
// a tag with a colon is a system tag (mode:, group:, grouptag:), written by the game only -xlinka
public static class WorldTags
{
    public const int MaxTags = 16;
    public const int MaxLength = 32;

    public static bool IsSystem(string? tag) => tag != null && tag.Contains(':');

    // normalized the way the service stores it, null when it breaks the rules
    public static string? Normalize(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
            return null;
        var tag = string.Join('-', raw.Trim().ToLowerInvariant().Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        if (tag.Length > MaxLength || !char.IsAsciiLetterOrDigit(tag[0]))
            return null;
        foreach (var c in tag)
        {
            if (!char.IsAsciiLetterLower(c) && !char.IsAsciiDigit(c) && c is not ('-' or '_' or '+' or '.'))
                return null;
        }
        return tag;
    }

    // valid tags once each in the given order, capped at MaxTags. system tags dropped, they aren't a world's own
    public static List<string> Clean(IEnumerable<string?>? raw)
    {
        var tags = new List<string>();
        if (raw == null)
            return tags;
        foreach (var entry in raw)
        {
            if (IsSystem(entry) || Normalize(entry) is not { } tag || tags.Contains(tag))
                continue;
            tags.Add(tag);
            if (tags.Count == MaxTags)
                break;
        }
        return tags;
    }

    // system tags first so a cut at the end never loses a mode, then the world's own
    public static List<string> Merge(IEnumerable<string>? listing, IEnumerable<string?>? own)
    {
        var merged = (listing ?? Array.Empty<string>()).Where(IsSystem).ToList();
        merged.AddRange(Clean(own));
        return merged;
    }
}
