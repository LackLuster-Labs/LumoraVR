// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Components;
using Lumora.Script;

namespace Lumora.Core.Scripting;

// locomotion holds are local and cannot target remote users - xlinka
[Node("Users/Movement/Hold Still", Capability.UsersAffect, Description = "Stops the person at this machine walking, jumping and turning with their controls, or lets them go again. They can still look around, and gravity still pulls them. For anyone else it fails.",
    Keywords = "freeze user, stand still, lock movement, stop walking, disable locomotion")]
public sealed class HoldUserStill : ActionNode
{
    public static void Run(ScriptContext ctx, User? user, bool still = true)
    {
        if (!ScriptReads.HereFor(ctx, user))
            return;
        if (ScriptReads.RootOf(user!)?.Slot?.GetComponent<LocomotionController>() is not { IsDestroyed: false } locomotion)
        {
            ctx.Fail("the user has no locomotion here");
            return;
        }
        locomotion.HeldStill = still;
    }
}
