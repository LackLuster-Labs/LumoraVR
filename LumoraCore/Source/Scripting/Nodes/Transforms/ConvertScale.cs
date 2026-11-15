// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Math;
using Lumora.Script;

namespace Lumora.Core.Scripting;

// a flattened axis divides as 1, not infinity
[Node("Transform/Conversion/Convert Scale", Capability.WorldRead, Description = "Carries a scale from one slot's space into another's, axis by axis with the rotations left out, the way a slot's world scale is its own times every parent's. ok is false, and the value as given, when a space wired to it is gone.")]
public sealed class ConvertScale : ReadNode
{
    [return: Port("converted")]
    public static float3 Run(ScriptContext ctx, [TellsUnwired] Slot? from, [TellsUnwired] Slot? to, [Default(1)] float3 scale, out bool ok)
    {
        ok = ScriptSpaces.Stand(ctx, from, to);
        return ok ? ScriptSpaces.Scale(from, to, scale) : scale;
    }
}
