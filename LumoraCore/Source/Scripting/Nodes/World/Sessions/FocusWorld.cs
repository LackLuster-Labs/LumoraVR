// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Script;

namespace Lumora.Core.Scripting;

[Node("World/Worlds/Focus World", Capability.UsersAffect, Description = "Brings a world open on this machine to the front for the person here, like picking it in the dash. Only from their own press, touch or grab, or a graph wholly theirs.",
    Keywords = "switch world, change world, swap world, go back to world, return to world, bring to front, world hop")]
public sealed class FocusWorld : ActionNode
{
    public static void Run(ScriptContext ctx, ScriptWorld? world)
    {
        if (!ScriptWorlds.Chose(ctx, out var refusal))
        {
            ctx.TurnDown(refusal);
            return;
        }
        if (ScriptWorlds.Reach(ctx, world, out var manager, out refusal) is not { } target)
        {
            ctx.Fail(refusal);
            return;
        }
        manager!.FocusWorld(target);
    }
}
