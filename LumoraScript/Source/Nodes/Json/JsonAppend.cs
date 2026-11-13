// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Script;

// the input array isn't changed, a null array starts empty
[Node("Data/JSON/Arrays/Append", Description = "The array with value on the end. ok is false, and the array as it was, when that would nest past the 64 levels JSON holds.")]
public sealed class JsonAppend<T> : ReadNode
{
    public static bool IsValidGenericType => ScriptJsonConvert.Carries(typeof(T));

    public static ScriptJsonArray Run(ScriptContextBase ctx, ScriptJsonArray? array, T value, out bool ok)
    {
        var start = array ?? ScriptJsonArray.Empty;
        try
        {
            var result = start.Add(ctx.Collections, ScriptJsonConvert.From(ctx.Collections, value));
            ok = true;
            return result;
        }
        catch (ScriptJsonTooDeepException)
        {
            ok = false;
            return start;
        }
    }
}
