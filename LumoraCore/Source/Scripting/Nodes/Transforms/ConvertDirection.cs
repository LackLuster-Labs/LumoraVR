// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Math;
using Lumora.Script;

namespace Lumora.Core.Scripting;

[Node("Transform/Conversion/Convert Direction", Capability.WorldRead, Description = "Carries a direction from one slot's space into another's with its length kept: a line drawn along it in the one space points along the answer in the other, however the slots are scaled. ok is false, and the value as given, when a space wired to it is gone.",
    Keywords = "local to global, global to local, local forward to world")]
public sealed class ConvertDirection : ReadNode
{
    [return: Port("converted")]
    public static float3 Run(ScriptContext ctx, [TellsUnwired] Slot? from, [TellsUnwired] Slot? to, [Default(0, 0, 1)] float3 direction, out bool ok)
    {
        ok = ScriptSpaces.Stand(ctx, from, to);
        return ok ? ScriptSpaces.Direction(from, to, direction) : direction;
    }
}
