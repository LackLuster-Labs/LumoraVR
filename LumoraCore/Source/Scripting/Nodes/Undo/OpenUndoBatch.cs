// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Script;

namespace Lumora.Core.Scripting;

// a begin inside an open batch joins it. a batch still open when the call ends closes then
[Node("Undo/Open Undo Batch", Description = "Opens an undo batch under description: every step recorded until Close Undo Batch is undone and redone as one.",
    Keywords = "redo, history, revert, ctrl z, undoable")]
[FormerName("BeginUndoBatch")]
public sealed class OpenUndoBatch : ActionNode
{
    public static void Run(ScriptContext ctx, string? description) => ctx.Undo.Begin(description);
}
