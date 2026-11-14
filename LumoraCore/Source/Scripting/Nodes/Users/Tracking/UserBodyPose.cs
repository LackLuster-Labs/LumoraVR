// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Math;
using Lumora.Script;

namespace Lumora.Core.Scripting;

[Node("Users/Body/Body Pose", Capability.UsersRead, Description = "Where a user's body is, in world space, as the user root reads it.",
    Keywords = "feet, hips, facing direction, forward direction, ground position, where standing")]
public sealed class UserBodyPose : ReadNode
{
    [return: Port("facing")]
    public static float3 Run(ScriptContext ctx, User? user, out floatQ facingRotation, out float3 feet, out floatQ feetRotation,
        out float3 hips, out floatQ hipsRotation)
    {
        facingRotation = feetRotation = hipsRotation = floatQ.Identity;
        feet = hips = default;
        if (!ScriptReads.Visible(ctx, user) || ScriptReads.RootOf(user) is not { } root || !ScriptReads.Visible(ctx, root.Slot))
            return default;
        facingRotation = root.LevelHeadRotation;
        feet = root.FeetPosition;
        feetRotation = root.FeetRotation;
        hips = root.HipsPosition;
        hipsRotation = root.HipsRotation;
        return facingRotation * float3.Backward;
    }
}
