// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Math;
using Lumora.Script;

namespace Lumora.Core.Scripting;

[Node("Users/Movement/Push", Capability.UsersAffect, Description = "Adds a velocity change to a user's movement, for effects such as jump pads or knockback. From the host this reaches anyone, on their own machine.",
    Keywords = "add velocity, apply force, launch, knockback, jump pad, boost")]
public sealed class PushUser : ActionNode
{
    public static void Run(ScriptContext ctx, User? user, [Default(0, 5, 0)] float3 velocity)
    {
        if (ScriptUserAsks.Away(ctx, user))
        {
            if (ScriptMotion.Finite(ctx, velocity))
                ScriptUserAsks.Send(ctx, user, new ScriptUserAsks.Request(ScriptUserAskKind.Push) { Vector = velocity });
            return;
        }
        if (ScriptMotion.OwnCharacter(ctx, user, velocity) is { } character)
            ScriptUserActions.Push(character, velocity, ScriptUserAsks.OnHost(ctx));
    }
}
