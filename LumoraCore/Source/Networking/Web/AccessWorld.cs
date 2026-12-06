// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;

namespace Lumora.Core.Networking.Web;

// persist consent only for a world id nobody in the session can make up. the host's own published record or saved
// item, or for a guest the id the session directory listed for the session it joined. everything else is session only
// Name is display text, never identity - xlinka
public readonly record struct AccessWorld(string Id, string Name)
{
    private const int MaxIdLength = 128;

    internal const string SessionPrefix = "S-";

    public bool IsLasting => !Id.StartsWith(SessionPrefix, StringComparison.Ordinal);

    public static AccessWorld Of(World world)
    {
        var id = world.IsAuthority ? world.ListingWorldId : world.JoinedWorldId;
        if (id != null && IsValidId(id) && !id.StartsWith(SessionPrefix, StringComparison.Ordinal))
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
