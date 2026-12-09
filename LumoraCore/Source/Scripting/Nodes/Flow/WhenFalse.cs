// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Script;

namespace Lumora.Core.Scripting;

// other half of When True, false after true fires once -xlinka
[Node("Flow/Watchers/When False", Description = "Fires once each time condition becomes false, not for the value it starts with. Runs on the runner's machine; with nobody set, on every machine, or only that person's on something under a person.",
    Keywords = "when false, falling edge, became false, becomes false, turns false, on false, edge, trigger once, condition")]
[FormerName("FireOnFalse", Ports = "onlyForUser=runner")]
public sealed class WhenFalse : EventNode<ConditionCheck>
{
    public static bool Fires(ScriptContext ctx, [Becomes(false)] bool condition = false, User? runner = null)
        => ScriptEventRules.Changes(ctx, runner);
}
