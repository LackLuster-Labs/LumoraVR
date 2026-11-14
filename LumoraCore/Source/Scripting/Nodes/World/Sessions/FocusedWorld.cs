// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Management;
using Lumora.Script;

namespace Lumora.Core.Scripting;

// a graph that isnt theirs only learns whether this world is in front, never what is instead -xlinka
[Node("World/Worlds/Focused World", Capability.WorldRead, Description = "The world in front on this machine and its name. A switch already asked for shows once it lands. A graph that isn't wholly the person's own only gets this world, and nothing while another is in front.",
    Keywords = "current world, active world, front world, which world, where am i")]
public sealed class FocusedWorld : ReadNode
{
    [return: Port("world")]
    public static ScriptWorld? Run(ScriptContext ctx, out string name)
    {
        name = string.Empty;
        if (ScriptWorlds.Manager(ctx) is not { } manager || manager.FocusedWorld is not { IsDestroyed: false } focused
            || !ScriptWorlds.Listed(manager, focused))
            return null;
        if (!ReferenceEquals(focused, ctx.World) && !ScriptWorlds.SeesOthers(ctx))
            return null;
        name = WorldManager.DisplayName(focused);
        return ScriptWorld.Of(focused);
    }
}
