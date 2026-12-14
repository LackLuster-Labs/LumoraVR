// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Math;
using Lumora.Script;

namespace Lumora.Core.Scripting;

// return zero for a missing hand; retain this retired node for saved graphs - xlinka
[Node("Users/Body/Hand Position", Capability.UsersRead, Hidden = true, Description = "Reads the world-space position of a user's hand. Retired: Tracked Slot on LeftHand or RightHand, then Position.")]
public sealed class HandPosition : ReadNode
{
    [return: Port("position")]
    public static float3 Run(ScriptContext ctx, User? user, bool left)
    {
        if (!ScriptReads.Visible(ctx, user))
            return default;
        var root = ScriptReads.RootOf(user);
        if (root == null || !ScriptReads.Visible(ctx, root.Slot))
            return default;
        var hand = left ? root.LeftHandSlot : root.RightHandSlot;
        return ScriptReads.Visible(ctx, hand) ? hand.GlobalPosition : default;
    }
}
