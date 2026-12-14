// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;

namespace Lumora.Core.WorldBrowsing;

// language, category and moods live in the session's own tag list next to the mode and group tags, so the directory, the
// LAN beacon and older builds pass them along without knowing them. the game's tags go first so a cut at the
// directory's tag limit never drops them -xlinka
public static class SessionListingTags
{
    public static bool IsListingTag(string? tag)
        => tag != null && (tag.StartsWith(SessionLanguages.TagPrefix, StringComparison.OrdinalIgnoreCase)
            || tag.StartsWith(SessionCategories.TagPrefix, StringComparison.OrdinalIgnoreCase)
            || tag.StartsWith(SessionMoods.TagPrefix, StringComparison.OrdinalIgnoreCase));

    // replaces whatever was stamped before. null or unknown values leave that part off
    public static void Stamp(List<string>? tags, string? language, string? category, IEnumerable<string?>? moods)
    {
        if (tags == null)
            return;
        tags.RemoveAll(IsListingTag);
        var stamped = new List<string>(5);
        if (SessionLanguages.Normalize(language) is { } code)
            stamped.Add(SessionLanguages.TagPrefix + code);
        if (SessionCategories.Normalize(category) is { } id)
            stamped.Add(SessionCategories.TagPrefix + id);
        foreach (var mood in SessionMoods.Clean(moods))
            stamped.Add(SessionMoods.TagPrefix + mood);
        int at = 0;
        while (at < tags.Count && tags[at] != null && tags[at].Contains(':'))
            at++;
        tags.InsertRange(at, stamped);
    }

    // anything malformed or unknown reads as not set
    public static void Read(IEnumerable<string>? tags, out string language, out string category, out List<string> moods)
    {
        language = string.Empty;
        category = string.Empty;
        moods = new List<string>(SessionMoods.Max);
        if (tags == null)
            return;
        foreach (var tag in tags)
        {
            if (tag == null)
                continue;
            if (language.Length == 0 && tag.StartsWith(SessionLanguages.TagPrefix, StringComparison.OrdinalIgnoreCase))
                language = SessionLanguages.Normalize(tag[SessionLanguages.TagPrefix.Length..]) ?? string.Empty;
            else if (category.Length == 0 && tag.StartsWith(SessionCategories.TagPrefix, StringComparison.OrdinalIgnoreCase))
                category = SessionCategories.Normalize(tag[SessionCategories.TagPrefix.Length..]) ?? string.Empty;
            else if (moods.Count < SessionMoods.Max && tag.StartsWith(SessionMoods.TagPrefix, StringComparison.OrdinalIgnoreCase)
                && SessionMoods.Normalize(tag[SessionMoods.TagPrefix.Length..]) is { } mood && !moods.Contains(mood))
                moods.Add(mood);
        }
    }
}
