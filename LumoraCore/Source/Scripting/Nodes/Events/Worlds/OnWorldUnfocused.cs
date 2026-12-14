// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Script;

namespace Lumora.Core.Scripting;

// the flag goes false once the other world is already in front, so Focused can name where they went. only a graph
// wholly theirs gets told though, anything else just hears that this world went behind -xlinka
[Node("World/Worlds/On World Unfocused", Description = "Another world came to the front on this machine. Focused is that one for a graph wholly the person's own, nothing for any other. Each machine hears only its own person's switch.",
    Keywords = "world unfocused, focus lost, switched away, went to another world, background, world hop")]
public sealed class OnWorldUnfocused : EventNode<WorldFocusLost>
{
    public static void Listen(EventHearing<WorldFocusLost> hearing)
        => ScriptWorlds.HearFocus(hearing, focused: false, localOnly: true, (world, _) =>
            new WorldFocusLost(world.WorldManager?.FocusedWorld is { } front && !ReferenceEquals(front, world)
                && ScriptWorlds.SeesOthers(hearing.Group, world) ? ScriptWorld.Of(front) : null));
}
