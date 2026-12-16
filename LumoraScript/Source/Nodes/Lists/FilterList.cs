// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Script;

[Node("Data/Lists/Filter List", Capability.Events, Description = "Asks a function about every item and gives a new list of the ones it said true for, in the same order. The function takes one item and gives a bool, pick it on the card and the type follows. The list itself stays as it is. A function that is missing, has other inputs or outputs, waits or stops leaves by failed with an empty result, and the card says why.",
    Keywords = "filter, where, keep, find all, matching items, remove if, higher order")]
[TakesFunction("item:T|keep:bool")]
public sealed class FilterList<T> : ActionNode
{
    private static readonly FunctionSignature Shape = FunctionShape.Of(typeof(FilterList<T>));

    [return: Port("result")]
    public static ScriptList<T> Run(ScriptContextBase ctx, ScriptList<T>? list, ScriptFunctionRef? function)
    {
        var result = new ScriptList<T>(ctx.Collections);
        if (ListCalls.Open(ctx, function, Shape, list) is not { } call)
            return result;
        foreach (var item in ListCalls.Copy(list!))
        {
            if (call.Call(new object?[] { item }) is not { } given)
                return new ScriptList<T>(ctx.Collections);
            if (ListCalls.As<bool>(given))
                result.Add(item);
        }
        return result;
    }
}
