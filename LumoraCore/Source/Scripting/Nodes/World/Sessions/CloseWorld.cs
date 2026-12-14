// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Management;
using Lumora.Script;

namespace Lumora.Core.Scripting;

// this world counts the same as any other, a world graph closing itself on a visitor is a kick by another name -xlinka
[Node("World/Worlds/Close World", Capability.UsersAffect, Description = "Leaves a world open on this machine, this one with nothing wired, and moves the person here on like leaving from the dash. Only from their own press, touch or grab, or a graph wholly theirs.",
    Keywords = "leave world, exit world, quit world, leave session, disconnect, go home, close session")]
public sealed class CloseWorld : ActionNode
{
    public static void Run(ScriptContext ctx, [TellsUnwired] ScriptWorld? world)
    {
        bool thisOne = world == null && ctx.IsUnwired(nameof(world));
        if (!ScriptWorlds.Chose(ctx, out var refusal))
        {
            ctx.TurnDown(refusal);
            return;
        }
        if (ScriptWorlds.Reach(ctx, thisOne ? ScriptWorld.Of(ctx.World) : world, out var manager, out refusal) is not { } target)
        {
            ctx.Fail(refusal);
            return;
        }
        if (WorldManager.IsLocalHome(target))
        {
            ctx.Fail(ScriptWorlds.HomeStays.Resolve());
            return;
        }
        if (ScriptWorlds.HasOthers(target))
        {
            ctx.Fail(ScriptWorlds.OthersIn.Resolve());
            return;
        }
        manager!.LeaveWorld(target);
    }
}
