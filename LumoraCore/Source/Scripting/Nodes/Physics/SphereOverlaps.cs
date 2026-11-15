// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Math;
using Lumora.Script;

namespace Lumora.Core.Scripting;

// a yes or no over what For Each In Sphere would walk, without the loop: world colliders only, people and what they
// wear never count, triggers only when asked -xlinka
[Node("Physics/Queries/Sphere Overlaps", Capability.Physics, Description = "Whether any collider reaches into a ball of radius metres at center, and how many do. Triggers count only when asked; people and what they wear never do.",
    Keywords = "check sphere, overlap test, touching, anything here, occupied, grounded check")]
[Evaluates(Evaluation.Held)]
public sealed class SphereOverlaps : ReadNode
{
    [return: Port("hit")]
    public static bool Run(ScriptContext ctx, float3 center, out int count, float radius = 0.25f, bool triggers = false, Slot? ignore = null)
    {
        count = 0;
        if (!ScriptPhysics.IsFinite(center) || !float.IsFinite(radius) || radius <= 0f)
            return false;
        ctx.CountCast();
        var hits = ctx.HitScratch;
        ctx.World.Physics.OverlapSphere(center, radius, hits, hitTriggers: triggers);
        foreach (var slot in hits)
        {
            if (!ScriptReads.Visible(ctx, slot) || ScriptReads.IsWornPart(slot))
                continue;
            if (ignore != null && (ReferenceEquals(slot, ignore) || slot.IsDescendantOf(ignore)))
                continue;
            count++;
        }
        hits.Clear();
        return count > 0;
    }
}
