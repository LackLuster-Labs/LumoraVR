// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Script;

namespace Lumora.Core.Scripting;

[Node("Variables/Scoped/Read Variable", Capability.WorldRead, Description = "Finds a named variable in the scope above a slot and reads its value, reporting whether it exists.",
    Keywords = "get variable, read var, scoped variable")]
public sealed class ReadScopedVariable<T> : ReadNode
{
    public static bool IsValidGenericType => ScriptScopedVariables.CanHold(typeof(T));

    [return: Port("value")]
    public static T Run(ScriptContext ctx, Slot? slot, string? path, out bool found)
    {
        found = ScriptScopedVariables.TryRead(ctx, slot, path, out T value);
        return value;
    }
}
