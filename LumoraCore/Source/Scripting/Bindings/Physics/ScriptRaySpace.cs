// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Math;

namespace Lumora.Core.Scripting;

internal static class ScriptRaySpace
{
    public static bool ToWorld(ScriptContext ctx, Slot? root, ref float3 origin, ref float3 direction, ref float range)
    {
        // no wire is world space. a wired root that reads null is lost, its numbers mean nothing so it fails
        if (root == null)
            return ctx.TookUnwired;
        if (!ScriptReads.Visible(ctx, root))
            return false;
        origin = root.LocalPointToGlobal(origin);
        if (ScriptPhysics.IsFinite(direction) && direction.LengthSquared >= 1e-12f)
        {
            var along = root.LocalDirectionToGlobal(direction.Normalized);
            range *= along.Length;
            direction = along;
        }
        return true;
    }
}
