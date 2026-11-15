// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Lumora.Core.Math;
using Lumora.Core.Physics;
using Lumora.Script;

namespace Lumora.Core.Scripting;

[Node("Physics/Queries/Raycast", Capability.Physics, Description = "The first collider along a ray from origin, no further than range metres, triggers only when asked.",
    Keywords = "ray, hit test, cast, shoot, laser, line of sight")]
[Evaluates(Evaluation.Held)]
public sealed class CastRay : ReadNode
{
    [return: Port("hit")]
    public static bool Run(ScriptContext ctx, float3 origin, [Default(0, 0, 1)] float3 direction, out Slot? slot, out float3 point, out float3 normal,
        out float distance, float range = 10f, bool triggers = false, bool usersOnly = false, Slot? ignore = null, [TellsUnwired] Slot? root = null)
    {
        if (!ScriptRaySpace.ToWorld(ctx, root, ref origin, ref direction, ref range) || !ScriptPhysics.CanCast(origin, direction, range))
            return ScriptPhysics.Report(ctx, false, default, out slot, out point, out normal, out distance);
        ctx.CountCast();
        var along = direction.Normalized;
        var ignoring = ScriptPhysics.Ignoring(ctx, ignore);
        PhysicsRaycastHit hit;
        bool struck = usersOnly
            ? ScriptPhysics.StrikePerson(ctx, origin, along, 0f, range, ignoring, out hit)
            : ScriptPhysics.StrikeFirst(ctx, origin, along, range, triggers, ignoring, out hit);
        return ScriptPhysics.Report(ctx, struck, hit, out slot, out point, out normal, out distance);
    }
}
