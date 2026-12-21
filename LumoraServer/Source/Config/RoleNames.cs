// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;

namespace Lumora.Server.Config;

// the roles a config can name. Host is never one of them, and the world's mode still decides which of these it offers -
// xlinka
public static class RoleNames
{
    public static readonly IReadOnlyList<string> Givable = new[] { "Admin", "Builder", "Moderator", "User", "Spectator" };

    public static string? Normalize(string? name, out string? problem)
    {
        problem = null;
        var text = name?.Trim() ?? string.Empty;
        if (text.Length == 0)
        {
            problem = "needs a role";
            return null;
        }
        if (string.Equals(text, "Host", StringComparison.OrdinalIgnoreCase))
        {
            problem = "Host can't be given to anyone, the server is the host";
            return null;
        }
        // the session screen calls Admin Co-host - xlinka
        if (string.Equals(text, "Co-host", StringComparison.OrdinalIgnoreCase) || string.Equals(text, "CoHost", StringComparison.OrdinalIgnoreCase))
            return "Admin";
        foreach (var role in Givable)
        {
            if (string.Equals(role, text, StringComparison.OrdinalIgnoreCase))
                return role;
        }
        problem = $"'{text}' is not a role, use one of {string.Join(", ", Givable)}";
        return null;
    }

    // accounts are U-<id>, letters digits - and _ only - xlinka
    public static bool IsAccountId(string? id) => id != null && id.StartsWith("U-", StringComparison.Ordinal) && id.Length > 2
        && WorldSource.IsPlainId(id);
}
