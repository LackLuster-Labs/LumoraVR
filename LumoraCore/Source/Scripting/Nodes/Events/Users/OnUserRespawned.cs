// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Lumora.Script;

namespace Lumora.Core.Scripting;

// a put back is a teleport on the persons own machine and nobody else can tell it from walking, so only that machine
// hears either kind. a new body also fires On User Spawned everywhere -xlinka
[Node("Users/Events/On User Respawned", Description = "The person at this machine was put back at the spawn by a respawn plane or a fall, or got a new body. Only their own machine hears it, New Body tells the two apart.",
    Keywords = "respawn, respawned, fell, fall, fell off, out of bounds, back to spawn, respawn plane, new body, reset player")]
public sealed class OnUserRespawned : EventNode<UserRespawned>
{
    public static void Listen(EventHearing<UserRespawned> hearing)
    {
        if (hearing.Home?.World is not { IsDestroyed: false } world)
            return;
        Action<World, User, bool> heard = (where, user, newBody) =>
        {
            if (ReferenceEquals(where, world))
                hearing.Raise(new UserRespawned(user, newBody));
        };
        LocalRespawn.Happened += heard;
        hearing.Until(() => LocalRespawn.Happened -= heard);
    }
}
