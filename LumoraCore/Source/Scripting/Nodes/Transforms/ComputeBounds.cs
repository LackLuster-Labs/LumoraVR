// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Math;
using Lumora.Script;

namespace Lumora.Core.Scripting;

// no wire on space is world space. a wired space that reads null is lost, world numbers would pass for numbers in it
[Node("Transform/Bounds/Compute Bounds", Capability.WorldRead, Description = "The box around what a slot and everything under it draws: each enabled mesh renderer's mesh bounds carried through its slot, a skinned mesh in its bind pose, inactive branches left out. Found is false when space is wired and gone.",
    Keywords = "bounding box, size, extents, dimensions, measure")]
public sealed class ComputeBounds : ReadNode
{
    public static void Run(ScriptContext ctx, Slot? slot, out BoundingBox bounds, out bool found, [TellsUnwired] Slot? space = null,
        bool includeInactive = false, string? tag = null)
    {
        bounds = BoundingBox.Empty;
        found = false;
        if (!ScriptReads.Visible(ctx, slot))
            return;
        if (space == null ? !ctx.TookUnwired : !ScriptReads.Visible(ctx, space))
            return;
        if (!ScriptSlotBounds.TryCompute(slot!, space, includeInactive, tag, out var measured))
            return;
        bounds = measured;
        found = true;
    }
}
