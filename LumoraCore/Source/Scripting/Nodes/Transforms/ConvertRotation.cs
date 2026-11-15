// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Math;
using Lumora.Script;

namespace Lumora.Core.Scripting;

[Node("Transform/Conversion/Convert Rotation", Capability.WorldRead, Description = "Carries a rotation from one slot's space into another's: the same turn, as the other slot sees it. ok is false, and the value as given, when a space wired to it is gone.",
    Keywords = "local to global, global to local, rotation to world, rotation to local")]
public sealed class ConvertRotation : ReadNode
{
    [return: Port("converted")]
    public static floatQ Run(ScriptContext ctx, [TellsUnwired] Slot? from, [TellsUnwired] Slot? to, [Default(0, 0, 0, 1)] floatQ rotation, out bool ok)
    {
        ok = ScriptSpaces.Stand(ctx, from, to);
        return ok ? ScriptSpaces.Rotation(from, to, rotation) : rotation;
    }
}
