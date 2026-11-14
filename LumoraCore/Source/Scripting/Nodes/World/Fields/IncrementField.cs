// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Numerics;
using Lumora.Script;

namespace Lumora.Core.Scripting;

[Node("World/Fields/Increment Field", Capability.WorldWrite, Description = "Adds one to a number field and reports whether the change was allowed and written.",
    Keywords = "add one, plus one, counter, count up")]
public sealed class IncrementField<T> : ActionNode where T : struct, INumber<T>
{
    [return: Port("value")]
    public static T Run(ScriptContext ctx, IField<T>? field, out bool written)
    {
        written = false;
        if (field == null || field.IsDestroyed)
        {
            ctx.Fail(field == null ? "no field" : "the field is gone");
            return default;
        }
        var next = unchecked(field.Value + T.One);
        ScriptWrites.Set(ctx, field, next);
        written = true;
        return next;
    }
}
