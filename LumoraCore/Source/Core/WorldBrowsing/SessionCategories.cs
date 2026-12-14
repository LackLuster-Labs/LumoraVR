// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Collections.Generic;
using System.Linq;

namespace Lumora.Core.WorldBrowsing;

// what a session is for, the host picks one on the start sheet. it travels as a session tag, TagPrefix and the id, so
// the live directory and old builds carry it untouched -xlinka
public static class SessionCategories
{
    public const string TagPrefix = "cat:";

    public static readonly IReadOnlyList<string> All = new[]
    {
        "hangout", "games", "music", "art", "building", "learning", "exploring", "roleplay", "avatars", "events",
    };

    // null when it isn't one of ours
    public static string? Normalize(string? raw)
    {
        var id = raw?.Trim().ToLowerInvariant();
        return !string.IsNullOrEmpty(id) && All.Contains(id) ? id : null;
    }
}
