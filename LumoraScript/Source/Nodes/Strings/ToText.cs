// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Script;

// numbers invariant and exact, struct numbers comma joined, a char as itself or by name if it wouldn't show
// a date, a span, a quantity in its base unit, an enum by name
[Node("Strings/To Text", Description = "Converts a value to text that Parse can read back.",
    Keywords = "stringify, as text, convert, string")]
public sealed class ToText<T> : ValueNode where T : struct
{
    private static readonly ScriptType Type = ScriptTypes.Get(typeof(T));

    public static string Run(T value) => ScriptTextForm.Format(Type, value);
}
