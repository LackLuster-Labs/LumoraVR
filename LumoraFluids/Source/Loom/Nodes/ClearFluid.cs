// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core;
using Lumora.Core.Math;
using Lumora.Core.Scripting;
using Lumora.Script;

namespace Lumora.Fluids;

// origin given means only that user's pour. host applies at once, elsewhere its a request, own fluid always goes and
// the rest needs system edit rights or moderator
// a Local script cant clear for all peers so it fails
[Node("Physics/Fluids/Clear Fluid", Capability.Physics, Description = "Removes all fluid from a system, or only the fluid poured by a specified user.")]
public sealed class ClearFluid : ActionNode
{
    public static void Run(ScriptContext ctx, Slot? system, User? origin = null)
    {
        var target = FluidScriptReach.System(ctx, system, fail: true);
        if (target == null)
            return;
        if (origin != null && !FluidScriptReach.Reached(ctx, origin, "origin"))
            return;
        if (FluidScriptReach.OnHost(ctx))
        {
            if (origin == null)
            {
                if (!FluidScriptReach.Command(target, FluidCommandKind.ClearAll, float3.Zero, 0f, 0f))
                    ctx.Fail("the clear could not be written down");
                return;
            }
            var ledger = FluidSpace.Ensure(ctx.World)?.LedgerOf(target);
            if (ledger == null)
            {
                ctx.Fail("the clear could not be written down");
                return;
            }
            foreach (int index in FluidRequestJudge.OriginsOf(ledger, origin.ReferenceID.RawValue))
                FluidScriptReach.Command(target, FluidCommandKind.ClearOrigin, float3.Zero, 0f, 0f, index);
            return;
        }
        // off the host only the local user's own fluid can be named, other fluid goes as remove-all
        // the host allows that for an editor or moderator
        bool own = origin != null && ReferenceEquals(origin, ctx.World.LocalUser);
        var request = own
            ? new FluidRequest(FluidRequestKind.ClearMine, target.ReferenceID.RawValue, float3.Zero, 0f, 0f, 0)
            : new FluidRequest(FluidRequestKind.Remove, target.ReferenceID.RawValue, float3.Zero, float.MaxValue, 0f, 0);
        FluidScriptReach.Ask(ctx, request);
    }
}
