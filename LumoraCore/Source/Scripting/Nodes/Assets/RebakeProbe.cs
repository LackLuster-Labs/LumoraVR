// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Components;
using Lumora.Script;

namespace Lumora.Core.Scripting;

// each capture renders six faces; reserve rebakes for scene changes - xlinka
[Node("Rendering/Rebake Probe", Capability.WorldWrite, Hidden = true, Description = "Retired: Call Method on the probe with method Rebake does the same. Captures what a reflection probe sees again, on every machine, the way its Rebake button does.")]
public sealed class RebakeProbe : ActionNode
{
    public static void Run(ScriptContext ctx, ReflectionProbe? probe)
    {
        if (!ScriptReads.Reached(ctx, probe, "probe"))
            return;
        ScriptWrites.Check(ctx, probe!.BakeGeneration);
        probe.Rebake();
    }
}
