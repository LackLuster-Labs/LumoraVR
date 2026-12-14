// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Core;

// saving a whole world out of a session. the host writes over it, the host and co-hosts take a copy, no role below
// gets either. checked where every world save goes, not only on the button - xlinka
public static class WorldSaveRights
{
    public static bool MayCopy(World? world) => IsHost(world) || IsCoHost(world);

    public static bool MaySaveOver(World? world) => IsHost(world);

    // the machine running it, local home included, or whoever holds the host role
    private static bool IsHost(World? world)
    {
        if (world == null || world.IsDestroyed)
            return false;
        if (world.IsAuthority)
            return true;
        var permissions = world.DataModelPermissions;
        var local = world.LocalUser;
        return permissions != null && local != null && ReferenceEquals(permissions.GetRole(local), permissions.HostRole);
    }

    // co-host itself or a role the host made to act like it
    private static bool IsCoHost(World? world)
    {
        var permissions = world?.DataModelPermissions;
        var local = world?.LocalUser;
        if (permissions == null || local == null)
            return false;
        var role = permissions.GetRole(local);
        return role != null && ReferenceEquals(role.ActsLike, permissions.AdminRole);
    }
}
