// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Script;

[Node("Data/JSON/Paths/Set Path", Description = "Returns JSON with a value changed at the given path, creating missing objects or array entries where possible. ok is false, and the JSON as it was, when it cannot, nesting past the 64 levels JSON holds included.")]
public sealed class JsonSetPath<T> : ReadNode
{
    public static bool IsValidGenericType => ScriptJsonConvert.Carries(typeof(T));

    public static ScriptJsonObject Run(ScriptContextBase ctx, ScriptJsonObject? @object, string? path, T value, out bool ok)
    {
        var start = @object ?? ScriptJsonObject.Empty;
        ok = false;
        if (!ScriptJsonPath.TryParse(path, out var parsed, out _) || parsed.Steps.Count == 0)
            return start;
        try
        {
            ok = parsed.TrySet(ctx.Collections, start, ScriptJsonConvert.From(ctx.Collections, value), out var result);
            return result;
        }
        catch (ScriptJsonTooDeepException)
        {
            return start;
        }
    }
}
