// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Lumora.Core;
using Lumora.Core.Math;
using Lumora.Core.Scripting;
using Lumora.Script;

namespace Lumora.Fluids;

[Node("Physics/Fluids/Emit Fluid", Capability.Physics, Description = "Pours a chosen amount of fluid at a point, with an initial velocity and spread.")]
public sealed class EmitFluid : ActionNode
{
    public static void Run(ScriptContext ctx, Slot? system, float3 point, float3 velocity, float litres = 0.1f, Slot? substance = null, float spread = 0.1f)
    {
        var target = FluidScriptReach.System(ctx, system, fail: true);
        if (target == null)
            return;
        if (!FluidScriptReach.Finite(point) || !FluidScriptReach.Finite(velocity))
        {
            ctx.Fail("the point or velocity is not a finite number");
            return;
        }
        if (!float.IsFinite(litres) || litres <= 0f)
        {
            ctx.Fail("litres has to be more than nothing");
            return;
        }
        if (!float.IsFinite(spread) || spread < 0f)
            spread = 0f;
        FluidScriptReach.CountEmit(ctx, litres);
        int index = FluidScriptReach.SubstanceIndex(target, substance);
        var local = target.Slot.GlobalPointToLocal(point);
        var along = target.Slot.GlobalDirectionToLocal(velocity);

        if (FluidScriptReach.OnHost(ctx))
        {
            if (!FluidScriptReach.Command(target, FluidCommandKind.Emit, point, spread, litres))
                ctx.Fail("the pour could not be written down");
            return;
        }
        FluidScriptReach.Ask(ctx, new FluidRequest(FluidRequestKind.Emit, target.ReferenceID.RawValue, local, spread, litres, 0, index, along));
    }
}
