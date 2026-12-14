// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Components;
using Lumora.Core.Math;
using Lumora.Script;

namespace Lumora.Core.Scripting;

[Node("Users/Movement/Set Gravity", Capability.UsersAffect, Description = "Sets the pull on a person in metres a second squared through the world; unwired is normal gravity, zero floats them. They turn to stand against it, and on a platform they ride it tips with the platform. From the host this reaches anyone, on their own machine.",
    Keywords = "character gravity, zero gravity, low gravity, weightless, walk on walls, upside down")]
public sealed class SetUserGravity : ActionNode
{
    public static void Run(ScriptContext ctx, User? user, [Default(0, -9.81, 0)] float3 gravity)
    {
        bool away = ScriptUserAsks.Away(ctx, user);
        if (!away && !ScriptReads.HereFor(ctx, user))
            return;
        if (!ScriptPhysics.IsFinite(gravity))
        {
            ctx.Fail("the gravity is not a finite number");
            return;
        }
        if (away)
        {
            ScriptUserAsks.Send(ctx, user!, new ScriptUserAsks.Request(ScriptUserAskKind.SetGravity) { Vector = gravity });
            return;
        }
        if (user!.Root?.Slot?.GetComponent<CharacterController>() is not { IsDestroyed: false } character)
        {
            ctx.Fail("the user has no body that walks here");
            return;
        }
        ScriptUserActions.SetGravity(ctx.World, user, character, gravity);
    }
}
