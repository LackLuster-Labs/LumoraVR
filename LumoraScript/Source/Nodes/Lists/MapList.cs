// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Script;

// the shape is checked before the first item so a wrong Function errors on an empty list too
// nothing goes out unless every call worked - xlinka
[Node("Data/Lists/Map List", Capability.Events, Description = "Runs a function on every item and gives a new list of what came back, in the same order. The function takes one item and gives one value, pick it on the card and the types follow. The list itself stays as it is. A function that is missing, has other inputs or outputs, waits or stops leaves by failed with an empty result, and the card says why.",
    Keywords = "map, transform, convert each, apply to all, select, project, higher order, for each into list")]
[TakesFunction("item:T|result:TTo")]
public sealed class MapList<T, TTo> : ActionNode
{
    private static readonly FunctionSignature Shape = FunctionShape.Of(typeof(MapList<T, TTo>));

    [return: Port("result")]
    public static ScriptList<TTo> Run(ScriptContextBase ctx, ScriptList<T>? list, ScriptFunctionRef? function)
    {
        var result = new ScriptList<TTo>(ctx.Collections);
        if (ListCalls.Open(ctx, function, Shape, list) is not { } call)
            return result;
        // a copy, the function may change the list it was called from
        foreach (var item in ListCalls.Copy(list!))
        {
            if (call.Call(new object?[] { item }) is not { } given)
                return new ScriptList<TTo>(ctx.Collections);
            result.Add(ListCalls.As<TTo>(given));
        }
        return result;
    }
}
