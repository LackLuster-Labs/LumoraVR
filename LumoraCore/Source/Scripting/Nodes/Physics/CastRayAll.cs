// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Lumora.Core.Math;
using Lumora.Core.Physics;
using Lumora.Script;

namespace Lumora.Core.Scripting;

// rays = one per thing struck plus one to find the end, or one in all for users
[Node("Physics/Queries/Raycast All", Capability.Physics, Description = "Every collider along a ray from origin, no further than range metres, nearest first: the slots struck, the points, the surface normals there and how far along each is, as lists that line up.",
    Keywords = "all hits, pierce, every hit")]
[Evaluates(Evaluation.Held)]
public sealed class CastRayAll : ReadNode
{
    [return: Port("count")]
    public static int Run(ScriptContext ctx, float3 origin, [Default(0, 0, 1)] float3 direction, out ScriptList<Slot> hits, out ScriptList<float3> points,
        out ScriptList<float3> normals, out ScriptList<float> distances, float range = 10f, bool triggers = false, bool usersOnly = false,
        Slot? ignore = null, [TellsUnwired] Slot? root = null)
    {
        hits = new ScriptList<Slot>(ctx.Collections);
        points = new ScriptList<float3>(ctx.Collections);
        normals = new ScriptList<float3>(ctx.Collections);
        distances = new ScriptList<float>(ctx.Collections);
        if (!ScriptRaySpace.ToWorld(ctx, root, ref origin, ref direction, ref range) || !ScriptPhysics.CanCast(origin, direction, range))
            return 0;
        ctx.CountCast();
        var along = direction.Normalized;
        var ignoring = ScriptPhysics.Ignoring(ctx, ignore);
        var found = new List<PhysicsRaycastHit>();
        if (usersOnly)
            ScriptPhysics.StrikePeople(ctx, origin, along, range, ignoring, found);
        else
            ScriptPhysics.StrikeAll(ctx, origin, along, range, triggers, ignoring, found);
        foreach (var hit in found)
        {
            hits.Add(hit.Slot!);
            points.Add(hit.Point);
            normals.Add(hit.Normal);
            distances.Add(hit.Distance);
        }
        return found.Count;
    }
}
