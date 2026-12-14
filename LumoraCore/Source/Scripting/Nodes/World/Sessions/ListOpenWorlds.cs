// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Collections.Generic;
using Lumora.Core.Management;
using Lumora.Script;

namespace Lumora.Core.Scripting;

// this machines own worlds, so every machine reads its own list. anyone elses graph only ever gets this world back -xlinka
[Node("World/Worlds/Open Worlds", Capability.WorldRead, Description = "Every world open on this machine as the dash lists them, loading ones too, with their names in the same order. A graph that isn't wholly the person's own only gets this world, unless they set the flow off themselves.",
    Keywords = "worlds list, open sessions, my worlds, session list, session manager, which worlds")]
public sealed class ListOpenWorlds : ReadNode
{
    [return: Port("worlds")]
    public static ScriptList<ScriptWorld> Run(ScriptContext ctx, out ScriptList<string> names)
    {
        var worlds = new ScriptList<ScriptWorld>(ctx.Collections);
        names = new ScriptList<string>(ctx.Collections);
        var open = new List<World>();
        if (ScriptWorlds.Manager(ctx) is { } manager && ScriptWorlds.SeesOthers(ctx))
            ScriptWorlds.Collect(manager, open);
        else
            open.Add(ctx.World);
        foreach (var world in open)
        {
            if (ScriptWorld.Of(world) is not { } handle)
                continue;
            worlds.Add(handle);
            names.Add(WorldManager.DisplayName(world));
        }
        return worlds;
    }
}
