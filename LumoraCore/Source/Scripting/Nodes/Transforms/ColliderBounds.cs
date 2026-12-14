// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Components;
using Lumora.Core.Math;
using Lumora.Script;

namespace Lumora.Core.Scripting;

// the box a slot's own colliders take up, where Compute Bounds reads what it draws. a trigger with nothing drawn on it
// has a box here and none there. no wire on space is world space -xlinka
[Node("Transform/Bounds/Collider Bounds", Capability.WorldRead, Description = "The box around the colliders on slot itself, triggers too, in space's coordinates or the world's. Found is false when slot has none switched on, or space is wired and gone.",
    Keywords = "collider box, trigger size, collision bounds, volume extents")]
public sealed class ColliderBounds : ReadNode
{
    public static void Run(ScriptContext ctx, Slot? slot, out BoundingBox bounds, out bool found, [TellsUnwired] Slot? space = null)
    {
        bounds = BoundingBox.Empty;
        found = false;
        if (!ScriptReads.Visible(ctx, slot))
            return;
        if (space == null ? !ctx.TookUnwired : !ScriptReads.Visible(ctx, space))
            return;
        var into = ScriptSpaces.FromWorld(space) * slot!.LocalToWorld;
        foreach (var component in slot.Components)
        {
            if (component is not Collider { IsDestroyed: false } collider || !collider.Enabled.Value)
                continue;
            var local = collider.GetLocalBounds();
            if (!(local.Min.x <= local.Max.x && local.Min.y <= local.Max.y && local.Min.z <= local.Max.z))
                continue;
            bounds.Encapsulate(local.Transformed(into));
            found = true;
        }
    }
}
