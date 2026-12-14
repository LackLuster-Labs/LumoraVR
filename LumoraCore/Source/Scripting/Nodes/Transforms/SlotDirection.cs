// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Math;
using Lumora.Script;

namespace Lumora.Core.Scripting;

// a slot the script can't see reads as unrotated
[Node("Transform/Directions/Direction", Capability.WorldRead, Hidden = true, Description = "Retired: Convert Direction from the slot, with nothing wired to to and the axis as the direction, does the same. Where one of the slot's own axes points in world space, as a unit direction: forward is its +z, up its +y, right its +x, carried through its rotation and every parent's as drawn.")]
public sealed class SlotDirection : ReadNode
{
    [return: Port("direction")]
    public static float3 Run(ScriptContext ctx, Slot? slot, SlotAxis axis)
        => ScriptSpaces.Direction(ScriptSpaces.Space(ctx, slot), null, ScriptSpaces.Axis(axis));
}
