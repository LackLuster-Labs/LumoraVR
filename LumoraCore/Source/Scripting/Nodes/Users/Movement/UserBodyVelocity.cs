// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Components;
using Lumora.Core.Math;
using Lumora.Script;

namespace Lumora.Core.Scripting;

// the local body reads the controller's own velocity so a read, a change and Set Velocity in one flow add up - xlinka
[Node("Users/Movement/Body Velocity", Capability.UsersRead, Description = "The velocity a user's walking body carries, in metres a second through the world: for the person at this machine the one Set Velocity writes and their next step carries on from, without their movement within the play space. For anyone else it is how they are seen to move.",
    Keywords = "character velocity, body speed, physics velocity, momentum, falling speed, add to velocity")]
public sealed class UserBodyVelocity : ReadNode
{
    [return: Port("velocity")]
    public static float3 Run(ScriptContext ctx, User? user)
    {
        if (!ScriptReads.Visible(ctx, user))
            return float3.Zero;
        if (ctx.IsMachineUser(user) && ScriptUserActions.Character(user!) is { Hook: ICharacterControllerHook } character)
            return character.BodyVelocity;
        return ScriptMotion.VelocityOf(ctx.World, user!);
    }
}
