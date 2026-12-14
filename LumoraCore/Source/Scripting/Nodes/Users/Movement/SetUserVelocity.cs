// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Math;
using Lumora.Script;

namespace Lumora.Core.Scripting;

[Node("Users/Movement/Set Velocity", Capability.UsersAffect, Description = "Sets how fast a user moves, in metres a second through the world. From the host this reaches anyone, on their own machine.",
    Keywords = "fling, launch, stop user, character velocity, user velocity")]
public sealed class SetUserVelocity : ActionNode
{
    public static void Run(ScriptContext ctx, User? user, float3 velocity)
    {
        if (ScriptUserAsks.Away(ctx, user))
        {
            if (ScriptMotion.Finite(ctx, velocity))
                ScriptUserAsks.Send(ctx, user, new ScriptUserAsks.Request(ScriptUserAskKind.SetVelocity) { Vector = velocity });
            return;
        }
        if (ScriptMotion.OwnCharacter(ctx, user, velocity) is { } character)
            ScriptUserActions.SetVelocity(character, velocity, ScriptUserAsks.OnHost(ctx));
    }
}
