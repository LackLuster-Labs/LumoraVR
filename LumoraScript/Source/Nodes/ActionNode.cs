// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Script;

// runs in the script principals scope so the gate judges a write as the authors own
// ctx.Fail, a refusal, a destroyed input by port name, ArgumentException or InvalidOperationException all mean
// outputs at defaults and it leaves by failed, nothing wired there and that chain ends. anything else thrown faults the call
public abstract class ActionNode : ScriptNode
{
    public const string NextExit = "next";
    public const string FailedExit = "failed";
}
