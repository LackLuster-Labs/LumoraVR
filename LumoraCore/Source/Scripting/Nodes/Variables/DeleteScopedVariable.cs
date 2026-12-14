// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Script;

namespace Lumora.Core.Scripting;

[Node("Variables/Scoped/Delete Variable", Capability.WorldStructure, Description = "Removes a named variable of this type from the scope a path reaches from slot: every component that holds its value goes, the ones that only follow it stay.",
    Keywords = "remove variable")]
public sealed class DeleteScopedVariable<T> : ActionNode
{
    public static bool IsValidGenericType => ScriptScopedVariables.CanHold(typeof(T));

    [return: Port("deleted")]
    public static bool Run(ScriptContext ctx, Slot? slot, string? path) => ScriptScopedVariables.Delete<T>(ctx, slot, path);
}
