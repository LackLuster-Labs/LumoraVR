// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Script;

namespace Lumora.Core.Scripting;

[Node("World/Components/Set Enabled", Capability.WorldWrite, Hidden = true, Description = "Retired: Set Field on the component's Enabled field, from Field Named or a field card, does the same. Turns a bound component on or off.")]
public sealed class SetEnabled : ActionNode
{
    public static void Run(ScriptContext ctx, Component? component, bool enabled)
    {
        if (ScriptReads.Reached(ctx, component))
            ScriptWrites.Set(ctx, component!.Enabled, enabled);
    }
}
