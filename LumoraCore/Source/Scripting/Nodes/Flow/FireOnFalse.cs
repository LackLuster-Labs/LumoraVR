// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Script;

namespace Lumora.Core.Scripting;

// other half of Fire On True, false after true fires once -xlinka
[Node("Flow/Fire On False", Description = "Fires once each time condition becomes false, not for the value it starts with. Runs on Only For User's machine; with nobody set, on every machine, or only that person's on something under a person.",
    Keywords = "fire on false, falling edge, became false, becomes false, turns false, on false, edge, trigger once, condition")]
public sealed class FireOnFalse : EventNode<ConditionCheck>
{
    public static bool Fires(ScriptContext ctx, [Becomes(false)] bool condition = false, User? onlyForUser = null)
        => ScriptEventRules.Changes(ctx, onlyForUser);
}
