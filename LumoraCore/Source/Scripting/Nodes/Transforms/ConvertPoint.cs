// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Math;
using Lumora.Script;

namespace Lumora.Core.Scripting;

[Node("Transform/Conversion/Convert Point", Capability.WorldRead, Description = "Carries a point from one slot's space into another's: with only from set, from that slot's own space into world space; with only to set, from world space into that slot's. ok is false, and the value as given, when a space wired to it is gone.",
    Keywords = "local to global, global to local, world to local, local to world")]
public sealed class ConvertPoint : ReadNode
{
    [return: Port("converted")]
    public static float3 Run(ScriptContext ctx, [TellsUnwired] Slot? from, [TellsUnwired] Slot? to, float3 point, out bool ok)
    {
        ok = ScriptSpaces.Stand(ctx, from, to);
        return ok ? ScriptSpaces.Point(from, to, point) : point;
    }
}
