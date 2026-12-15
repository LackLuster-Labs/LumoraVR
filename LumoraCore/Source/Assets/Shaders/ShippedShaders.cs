// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;

namespace Lumora.Core.Assets;

// which files a material may name by path. the path syncs, so it comes from anyone in the session, and a file on this
// disk, a network share or the download cache would be opened as it is with no gate in front. only the shaders that came
// with the game, everything else goes through its source -xlinka
public static class ShippedShaders
{
    private static readonly string[] Roots = { "res://Shaders/", "res://Modules/", "res://Assets/" };

    public static bool Allows(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
            return false;
        if (path.StartsWith("lumres://", StringComparison.OrdinalIgnoreCase))
            path = "res://" + path["lumres://".Length..].TrimStart('/');
        if (!path.EndsWith(".gdshader", StringComparison.OrdinalIgnoreCase))
            return false;
        foreach (var root in Roots)
        {
            if (path.StartsWith(root, StringComparison.Ordinal))
                return path.IndexOfAny(new[] { ':', '\\', '\0' }, "res:".Length) < 0 && !path.Contains("..", StringComparison.Ordinal);
        }
        return false;
    }
}
