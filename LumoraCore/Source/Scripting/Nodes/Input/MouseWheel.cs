// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Math;
using Lumora.Script;

namespace Lumora.Core.Scripting;

// notches this frame, up positive. both adds sideways scroll as x, right positive, with vertical as y
// x stays 0 where the platform reports no sideways scroll. a remote users is what arrived since this machines last frame
[Node("Input/Mouse/Mouse Scroll", Capability.Input, Description = "Reads this frame's vertical and horizontal mouse-wheel movement in notches. User unwired reads this machine's, so in a flow on the host, the host's. Wire User to read that person's from any machine.",
    Keywords = "wheel, scroll, scroll wheel")]
public sealed class MouseWheel : ReadNode
{
    [return: Port("scroll")]
    public static float Run(ScriptContext ctx, out float2 both, [TellsUnwired] User? user = null)
    {
        both = default;
        if (!ScriptMouse.Here(ctx, user, out var feed))
            return feed?.Scroll(out both) ?? 0f;
        var mouse = ScriptInput.Of(ctx)?.Mouse;
        float vertical = mouse?.ScrollWheelDelta.Value ?? 0f;
        both = new float2(mouse?.HorizontalScrollDelta.Value ?? 0f, vertical);
        return vertical;
    }
}
