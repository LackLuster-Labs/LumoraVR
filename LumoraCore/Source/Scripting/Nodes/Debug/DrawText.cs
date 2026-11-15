// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Math;
using Lumora.Script;

namespace Lumora.Core.Scripting;

[Node("Debug/Drawing/Draw Text", Description = "Draws text at a point for seconds, one frame for 0, size metres a line, centred on the point and turned to face whoever is looking on that machine.")]
public sealed class DrawText : ActionNode
{
    public static void Run(ScriptContext ctx, float3 position, string? text, [Default(1)] color color, float size = 0.1f, float seconds = 0f,
        [TellsUnwired] Slot? space = null)
        => ScriptDrawings.Label(ctx, position, text, size, color, seconds, space);
}
