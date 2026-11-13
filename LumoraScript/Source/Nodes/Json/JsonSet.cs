// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Script;

[Node("Data/JSON/Objects/Set", Description = "The object with key set to value: a key it has keeps its place, a new one goes on the end. ok is false, and the object as it was, with no key or when that would nest past the 64 levels JSON holds.",
    Keywords = "write key, property, field, put")]
public sealed class JsonSet<T> : ReadNode
{
    public static bool IsValidGenericType => ScriptJsonConvert.Carries(typeof(T));

    public static ScriptJsonObject Run(ScriptContextBase ctx, ScriptJsonObject? @object, string? key, T value, out bool ok)
    {
        var start = @object ?? ScriptJsonObject.Empty;
        ok = false;
        if (key == null)
            return start;
        try
        {
            var result = start.Set(ctx.Collections, key, ScriptJsonConvert.From(ctx.Collections, value));
            ok = true;
            return result;
        }
        catch (ScriptJsonTooDeepException)
        {
            return start;
        }
    }
}
