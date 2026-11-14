// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Components;
using Lumora.Script;

namespace Lumora.Core.Scripting;

// open only for the local user's own input or a wholly owned graph; execution on every peer grants no travel permission - xlinka
[Node("World/Worlds/Open World", Capability.UsersAffect, Description = "Takes the person at this machine to a world from a world orb, a published world id or a session id, through the same checks as an orb. Only from their own press, touch or grab, or a graph wholly theirs.",
    Keywords = "join world, go to world, enter world, visit world, travel, world hop, hop worlds, teleport to world, world orb, portal, published world, saved world, session, business card, invite")]
[Answers("opened", "failed")]
public sealed class OpenWorld : AwaitNode<WorldOpened>
{
    public static void Start(ScriptContext ctx, AwaitTicket<WorldOpened> ticket, WorldLink? link = null, string? publishedWorld = null,
        string? session = null, bool focusWhenReady = true)
        => ScriptWorldDoors.Open(ctx, ticket, link, publishedWorld, session, focusWhenReady);
}
