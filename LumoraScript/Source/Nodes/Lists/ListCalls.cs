// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Collections.Generic;

namespace Lumora.Script;

internal static class ListCalls
{
    // null when the function or the list is missing, the reason already told. both get checked before any item
    public static ScriptFunctionCall? Open(ScriptContextBase ctx, ScriptFunctionRef? function, FunctionSignature shape, ScriptCollection? list)
    {
        var call = ctx.OpenFunction(function, shape);
        if (call == null || list != null)
            return call;
        ctx.Fail("no list");
        return null;
    }

    public static T[] Copy<T>(ScriptList<T> list)
    {
        var items = new T[list.Count];
        for (int i = 0; i < items.Length; i++)
            items[i] = list.Items[i];
        return items;
    }

    public static ScriptList<T> Made<T>(ScriptContextBase ctx, IReadOnlyList<T> items)
    {
        var made = new ScriptList<T>(ctx.Collections);
        for (int i = 0; i < items.Count; i++)
            made.Add(items[i]);
        return made;
    }

    public static T As<T>(object?[] given) => given.Length > 0 && given[0] is T value ? value : default!;
}
