// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Components;
using Lumora.Core.Math;
using Lumora.Script;

namespace Lumora.Core.Scripting;

[Node("Users/Movement/Gravity", Capability.UsersRead, Description = "The pull on a person through the world in metres a second squared, what it comes to at their size, and which way is up for them. Zero is floating; up is then the last one they had.",
    Keywords = "character gravity, user gravity, weightless, which way is up, fall direction")]
public sealed class UserGravity : ReadNode
{
    [return: Port("gravity")]
    public static float3 Run(ScriptContext ctx, User? user, out float3 scaled, out float3 up)
    {
        scaled = float3.Zero;
        up = float3.Up;
        if (!ScriptReads.Visible(ctx, user) || ScriptReads.RootOf(user) is not { IsDestroyed: false } root
            || root.Slot?.GetComponent<CharacterController>() is not { IsDestroyed: false } character)
            return float3.Zero;
        float3 pull = character.Pull;
        scaled = pull * root.GlobalScale;
        up = character.Up;
        return pull;
    }
}
