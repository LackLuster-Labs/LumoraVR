// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Warden;

namespace Lumora.Core;

// who builders only things answer, the host always, anyone else needs a role that edits what isnt theirs in a world
// that lets people build. read live so losing the role locks them out straight away - xlinka
public static class BuilderAccess
{
    public static bool Allows(User? user)
    {
        var world = user?.World;
        if (user == null || user.IsDestroyed || world == null || world.IsDestroyed)
            return false;
        if (user.IsHost)
            return true;
        if (!world.AllowsWorldEditing)
            return false;
        var permissions = world.DataModelPermissions;
        return permissions == null || permissions.GetRole(user).Allows(PermissionAction.Mutation, ownsTarget: false);
    }
}
