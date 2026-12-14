// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Script;

[Node("Flow/Failure Reason", Description = "Why the last action that failed failed: readable along its failed exit and anywhere after it, and kept until another action fails, so a Display on it shows the latest failure.",
    Keywords = "error, error message, why failed, last error, exception")]
public sealed class FailureReason : ReadNode
{
    [return: Port("reason")]
    public static string Run(ScriptContextBase ctx) => ctx.FailureReason;
}
