// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Math;
using Lumora.Script;

namespace Lumora.Core.Scripting;

// a remote user's is what arrived since this machine's last frame, nothing lost or double counted
// pixels only while the pointer is over their window, look always
[Node("Input/Mouse/Mouse Movement", Capability.Input, Description = "Mouse movement this frame, in screen pixels and as the adjusted movement mouse look uses. User unwired reads this machine's, so in a flow on the host, the host's. Wire User to read that person's from any machine.",
    Keywords = "cursor, pointer, mouse delta")]
public sealed class MouseMotion : ReadNode
{
    [return: Port("pixels")]
    public static float2 Run(ScriptContext ctx, out float2 look, [TellsUnwired] User? user = null)
    {
        look = default;
        if (!ScriptMouse.Here(ctx, user, out var feed))
            return feed?.Movement(out look) ?? default;
        var mouse = ScriptInput.Of(ctx)?.Mouse;
        look = mouse?.DirectDelta.Value ?? default;
        return mouse?.DesktopPosition.Delta ?? default;
    }
}
