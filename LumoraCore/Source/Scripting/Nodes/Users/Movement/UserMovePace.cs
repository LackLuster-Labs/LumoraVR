// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Components;
using Lumora.Script;

namespace Lumora.Core.Scripting;

// remote bodies expose their local default pace rather than the owners private settings - xlinka
[Node("Users/Movement/Move Pace", Capability.UsersRead, Description = "How fast a person walks and runs and how fast they leave the ground on a jump, in metres a second, as their body here has it.",
    Keywords = "walk speed, run speed, sprint speed, jump speed, jump height, movement speed")]
public sealed class UserMovePace : ReadNode
{
    [return: Port("walk")]
    public static float Run(ScriptContext ctx, User? user, out float run, out float jump)
    {
        run = jump = 0f;
        if (!ScriptReads.Visible(ctx, user) || ScriptUserActions.Character(user!) is not { } character)
            return 0f;
        run = character.Speed * character.SprintMultiplier;
        jump = character.JumpSpeed;
        return character.Speed;
    }
}
