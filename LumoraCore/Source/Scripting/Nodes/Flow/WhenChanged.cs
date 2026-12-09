// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Script;

namespace Lumora.Core.Scripting;

// When True for any value or reference, checked every frame. the first value is only stored, each frame that finds
// it changed fires once
// a destroyed target reads as null. who it fires for is ScriptEventRules.Changes -xlinka
[Node("Flow/Watchers/When Changed", Description = "Fires once each time value changes, not for the value it starts with. Runs on the runner's machine; with nobody set, on every machine, or only that person's on something under a person.",
    Keywords = "on change, changed, value changed, when changes, watch, detect change, on value change")]
[FormerName("FireOnChange", Ports = "onlyForUser=runner")]
public sealed class WhenChanged<T> : EventNode<ConditionCheck>
{
    public static bool Fires(ScriptContext ctx, [Becomes] T value = default!, User? runner = null)
        => ScriptEventRules.Changes(ctx, runner);
}
