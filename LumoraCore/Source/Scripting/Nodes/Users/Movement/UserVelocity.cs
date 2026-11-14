// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Math;
using Lumora.Script;

namespace Lumora.Core.Scripting;

[Node("Users/Movement/Velocity", Capability.UsersRead, Description = "Reads a user's movement speed and direction in world space, including movement within their play space.",
    Keywords = "speed, how fast, movement speed, user speed")]
public sealed class UserVelocity : ReadNode
{
    [return: Port("velocity")]
    public static float3 Run(ScriptContext ctx, User? user)
        => ScriptReads.Visible(ctx, user) ? ScriptMotion.VelocityOf(ctx.World, user!) : float3.Zero;
}
