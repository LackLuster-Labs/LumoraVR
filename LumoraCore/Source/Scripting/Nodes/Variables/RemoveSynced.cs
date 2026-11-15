// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Lumora.Core.Components.Scripting;
using Lumora.Script;

namespace Lumora.Core.Scripting;

[Node("Variables/Synced/Remove Synced", Capability.Events, Description = "Drops a synced value these nodes keep, freeing its place under the object's limit.",
    Keywords = "synced variable, shared value, delete synced value")]
public sealed class RemoveSynced : ActionNode
{
    public static void Run(ScriptContext ctx, string? name)
    {
        if (string.IsNullOrEmpty(name))
        {
            ctx.Fail("no name");
            return;
        }
        if (ctx.Self?.GetComponent<ScriptObjectState>() is { IsDestroyed: false } state)
            state.RemoveSynced(name);
    }
}
