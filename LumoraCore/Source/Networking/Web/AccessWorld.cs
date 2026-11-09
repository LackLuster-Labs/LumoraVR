// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;

namespace Lumora.Core.Networking.Web;

// persist consent only for the host's verified published record or saved item; guests use session tokens
// Name is display text, never identity - xlinka
public readonly record struct AccessWorld(string Id, string Name)
{
    private const int MaxIdLength = 128;

    internal const string SessionPrefix = "S-";

    public bool IsLasting => !Id.StartsWith(SessionPrefix, StringComparison.Ordinal);

    public static AccessWorld Of(World world)
    {
        if (world.IsAuthority && world.ListingWorldId is { } id && IsValidId(id) && !id.StartsWith(SessionPrefix, StringComparison.Ordinal))
            return new AccessWorld(id, world.Name);
        return new AccessWorld(world.SessionAccessId, world.Name);
    }

    // goes into a stored key, so nothing that could pass for the key's other parts
    internal static bool IsValidId(string? id)
    {
        if (string.IsNullOrEmpty(id) || id.Length > MaxIdLength)
            return false;
        foreach (char c in id)
        {
            if (c is not ((>= 'a' and <= 'z') or (>= 'A' and <= 'Z') or (>= '0' and <= '9') or '-' or '_' or '.'))
                return false;
        }
        return true;
    }
}
