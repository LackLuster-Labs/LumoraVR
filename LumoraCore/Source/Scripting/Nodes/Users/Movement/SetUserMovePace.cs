// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Script;

namespace Lumora.Core.Scripting;

// movement pace is local and sprint cannot reduce speed below walking - xlinka
[Node("Users/Movement/Set Move Pace", Capability.UsersAffect, Description = "Sets how fast the person at this machine walks and runs and how fast they leave the ground on a jump, in metres a second. Their own machine moves them, so for anyone else it fails.",
    Keywords = "walk speed, run speed, sprint speed, jump speed, jump height, movement speed, slow down, speed up")]
public sealed class SetUserMovePace : ActionNode
{
    public static void Run(ScriptContext ctx, User? user, float walk = 5f, float run = 8.5f, float jump = 6f)
    {
        if (!ScriptReads.HereFor(ctx, user))
            return;
        if (!float.IsFinite(walk) || !float.IsFinite(run) || !float.IsFinite(jump) || walk < 0f || run < 0f || jump < 0f)
        {
            ctx.Fail("a pace is not a number of zero or more");
            return;
        }
        if (ScriptUserActions.Character(user!) is not { } character)
        {
            ctx.Fail("the user has no body that walks here");
            return;
        }
        character.Speed = walk;
        character.SprintMultiplier = walk > 0f && run > walk ? run / walk : 1f;
        character.JumpSpeed = jump;
    }
}
