// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Math;
using Lumora.Script;

namespace Lumora.Core.Scripting;

[Node("Transform/Conversion/Convert Vector", Capability.WorldRead, Description = "Carries an offset from one slot's space into another's, turned and scaled but not moved, so its length changes with the scale. ok is false, and the value as given, when a space wired to it is gone.",
    Keywords = "local to global, global to local, offset to world")]
public sealed class ConvertVector : ReadNode
{
    [return: Port("converted")]
    public static float3 Run(ScriptContext ctx, [TellsUnwired] Slot? from, [TellsUnwired] Slot? to, float3 vector, out bool ok)
    {
        ok = ScriptSpaces.Stand(ctx, from, to);
        return ok ? ScriptSpaces.Vector(from, to, vector) : vector;
    }
}
