// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Components.Scripting;
using Lumora.Core.Math;
using Lumora.Script;

namespace Lumora.Core.Scripting;

[Node("Rendering/Flash Highlight", Capability.WorldRead, Description = "Briefly highlights an object and its children, then fades the highlight away.",
    Keywords = "outline, glow, indicate")]
public sealed class FlashHighlight : ActionNode
{
    public const int WarnParts = 512;

    [return: Port("shown")]
    public static int Run(ScriptContext ctx, Slot? root, [Default(1)] color color, float seconds = 0.5f, bool meshes = true, bool colliders = true,
        bool hidden = false, bool follow = true)
    {
        if (!ScriptReads.Reached(ctx, root, "root"))
            return 0;
        int shown = ScriptDrawingLayer.For(ctx.World).AddFlash(root!, ScriptDrawings.Shade(color), ScriptDrawings.Seconds(seconds),
            meshes, colliders, hidden, follow);
        if (shown > WarnParts)
            ctx.Warn(ScriptWarning.Drawings, $"one flash of {shown:N0} things");
        return shown;
    }
}
