// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Script;

namespace Lumora.Core.Scripting;

// checked every frame. the starting value is only stored, true after false fires once and not again till its been
// false
// who it fires for is ScriptEventRules.Changes -xlinka
[Node("Flow/Fire On True", Description = "Fires once each time condition becomes true, not for the value it starts with. Runs on Only For User's machine; with nobody set, on every machine, or only that person's on something under a person.",
    Keywords = "fire on true, rising edge, became true, becomes true, turns true, on true, edge, trigger once, condition")]
public sealed class FireOnTrue : EventNode<ConditionCheck>
{
    public static bool Fires(ScriptContext ctx, [Becomes(true)] bool condition = false, User? onlyForUser = null)
        => ScriptEventRules.Changes(ctx, onlyForUser);
}
