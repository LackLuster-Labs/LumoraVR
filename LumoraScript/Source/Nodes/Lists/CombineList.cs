// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Script;

[Node("Data/Lists/Combine List", Capability.Events, Description = "Works a list down to one value. The function takes the value so far and the next item and gives the new value so far, starting from start, so a function that adds its two inputs gives the sum. Pick it on the card and the types follow. An empty list gives start. A function that is missing, has other inputs or outputs, waits or stops leaves by failed with result at start, and the card says why.",
    Keywords = "combine, reduce, fold, aggregate, accumulate, sum with function, higher order")]
[TakesFunction("soFar:TTotal,item:T|result:TTotal")]
public sealed class CombineList<T, TTotal> : ActionNode
{
    private static readonly FunctionSignature Shape = FunctionShape.Of(typeof(CombineList<T, TTotal>));

    [return: Port("result")]
    public static TTotal? Run(ScriptContextBase ctx, ScriptList<T>? list, ScriptFunctionRef? function, TTotal? start)
    {
        if (ListCalls.Open(ctx, function, Shape, list) is not { } call)
            return start;
        var soFar = start;
        foreach (var item in ListCalls.Copy(list!))
        {
            if (call.Call(new object?[] { soFar, item }) is not { } given)
                return start;
            soFar = ListCalls.As<TTotal>(given);
        }
        return soFar;
    }
}
