// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Script;

namespace Lumora.Core.Scripting;

[Node("Variables/Scoped/Create Variable", Capability.WorldStructure, Description = "Makes a named variable in the scope a path reaches from slot, holding value: a variable component on the scope's own slot, or on slot itself with onSlot.",
    Keywords = "add variable, new variable, make variable")]
public sealed class CreateScopedVariable<T> : ActionNode
{
    public static bool IsValidGenericType => ScriptScopedVariables.CanHold(typeof(T));

    [return: Port("created")]
    public static bool Run(ScriptContext ctx, Slot? slot, string? path, T value, out bool exists, bool onSlot = false, bool saved = true)
        => ScriptScopedVariables.Create(ctx, slot, path, value, onSlot, saved, out exists);
}
