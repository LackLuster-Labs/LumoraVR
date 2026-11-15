// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Math;
using Lumora.Script;

namespace Lumora.Core.Scripting;

// empty bounds stay empty - xlinka
[Node("Transform/Conversion/Convert Bounds", Capability.WorldRead, Description = "Carries a box from one slot's space into another's: the box around its eight corners carried through, so a turn between the spaces makes it grow. ok is false, and the value as given, when a space wired to it is gone.")]
public sealed class ConvertBounds : ReadNode
{
    [return: Port("converted")]
    public static BoundingBox Run(ScriptContext ctx, [TellsUnwired] Slot? from, [TellsUnwired] Slot? to, BoundingBox bounds, out bool ok)
    {
        ok = ScriptSpaces.Stand(ctx, from, to);
        return ok ? ScriptSpaces.Bounds(from, to, bounds) : bounds;
    }
}
