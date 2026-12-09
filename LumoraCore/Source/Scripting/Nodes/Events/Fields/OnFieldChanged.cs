// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Script;

namespace Lumora.Core.Scripting;

[Node("World/Fields/On Field Changed", Description = "The field bound as its source changed, by anyone. changedBy names who, when it was another machine's write; a change made on this machine names nobody.",
    Keywords = "changed, on change, field changed, watch, listen")]
[SourcedEvent("anyfield")]
[FormerName("OnValueChanged", Ports = "onlyForUser=runner")]
public sealed class OnFieldChanged : EventNode<FieldChanged>
{
    public static bool Fires(ScriptContext ctx, User? runner = null) => ScriptEventRules.Changes(ctx, runner);
}
