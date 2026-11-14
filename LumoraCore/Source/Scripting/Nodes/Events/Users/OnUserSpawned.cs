// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Script;

namespace Lumora.Core.Scripting;

[Node("Users/Events/On User Spawned", Description = "Someone's body appeared in the world: their root is there with a head.",
    Keywords = "spawn, respawn, player spawned")]
public sealed class OnUserSpawned : EventNode<UserSpawned>
{
    public static bool Fires(ScriptContext ctx, bool onlyHost = true) => ScriptEventRules.HostIfAsked(ctx, onlyHost);
}
