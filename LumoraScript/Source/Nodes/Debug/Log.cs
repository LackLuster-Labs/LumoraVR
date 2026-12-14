// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Script;

// every line is written, repeats included. past 10 lines a second the script gets a warning
[Node("Debug/Log", Description = "A line in the log of the machine running the script, under the name of the nodes' object.",
    Keywords = "print, console, debug log, output, trace")]
public sealed class Log : ActionNode
{
    public static void Run(ScriptContextBase ctx, string? text) => ctx.Log(text);
}
