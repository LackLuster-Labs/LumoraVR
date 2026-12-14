// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;

namespace Lumora.Core;

// this machines own user put back at the spawn by a respawn plane or the fall line, or handed a new body
// both only ever happen on that users machine, nobody else can tell a put back from walking there -xlinka
internal static class LocalRespawn
{
    public static event Action<World, User, bool>? Happened;

    public static void Tell(World? world, User? user, bool newBody)
    {
        if (world == null || world.IsDestroyed || user == null || user.IsDestroyed || !ReferenceEquals(user, world.LocalUser))
            return;
        Happened?.Invoke(world, user, newBody);
    }
}
