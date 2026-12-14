// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Lumora.Core.Components.Network;

namespace Lumora.Core.Components.UI.Worlds;

internal sealed class WorldGroup
{
    public readonly string Key;
    public string DisplayName = string.Empty;
    public readonly List<SessionListEntry> Sessions = new();

    public WorldGroup(string key)
    {
        Key = key;
    }

    public int TotalUsers
    {
        get
        {
            int total = 0;
            for (int i = 0; i < Sessions.Count; i++)
                total += Sessions[i].ActiveUsers;
            return total;
        }
    }

    public SessionListEntry? Preferred
    {
        get
        {
            SessionListEntry? best = null;
            for (int i = 0; i < Sessions.Count; i++)
            {
                var entry = Sessions[i];
                if (!entry.HasSpace)
                    continue;
                if (best == null || entry.ActiveUsers > best.ActiveUsers)
                    best = entry;
            }
            return best ?? (Sessions.Count > 0 ? Sessions[0] : null);
        }
    }

    public static string KeyOf(SessionListEntry entry)
        => string.IsNullOrEmpty(entry.WorldId) ? NormalizeName(entry.Name) : "id:" + entry.WorldId;

    public static string NormalizeName(string? name)
    {
        if (string.IsNullOrWhiteSpace(name))
            return "(unnamed)";
        var buffer = new System.Text.StringBuilder(name.Length);
        bool lastWasSpace = false;
        for (int i = 0; i < name.Length; i++)
        {
            char c = name[i];
            if (char.IsWhiteSpace(c))
            {
                if (buffer.Length > 0)
                    lastWasSpace = true;
                continue;
            }
            if (lastWasSpace)
            {
                buffer.Append(' ');
                lastWasSpace = false;
            }
            buffer.Append(char.ToLowerInvariant(c));
        }
        return buffer.Length == 0 ? "(unnamed)" : buffer.ToString();
    }

    // ParseMode returns Builder with no tag which would chip every session without an announced mode
    // directory tags guarantee fuck all so use the read that can return unknown, no chip then -xlinka
    public static bool TryReadMode(IEnumerable<string>? tags, out WorldMode mode)
    {
        mode = WorldMode.Builder;
        if (tags == null)
            return false;
        foreach (var tag in tags)
        {
            if (tag == null || !tag.StartsWith("mode:", StringComparison.OrdinalIgnoreCase))
                continue;
            if (Enum.TryParse(tag.Substring(5), ignoreCase: true, out WorldMode parsed))
            {
                mode = parsed;
                return true;
            }
        }
        return false;
    }
}
