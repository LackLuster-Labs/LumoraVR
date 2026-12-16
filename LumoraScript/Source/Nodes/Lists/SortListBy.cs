// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;

namespace Lumora.Script;

// one call an item and not one a comparison, then sorted on what came back. text in character code order like Sort, so
// every machine lands on the same list
[Node("Data/Lists/Sort List By", Capability.Events, Description = "Gives the items in a new order, by what a function gives for each one, smallest first, or largest first with descending. Items with the same value keep their order, text goes by character code. The function takes one item and gives a number, a text or anything else with an order, pick it on the card and the types follow. The list itself stays as it is. A function that is missing, has other inputs or outputs, waits or stops leaves by failed with the items in their old order, and the card says why.",
    Keywords = "sort by, order by, rank by, arrange by key, sort with function, higher order")]
[TakesFunction("item:T|by:TKey")]
public sealed class SortListBy<T, TKey> : ActionNode where TKey : IComparable<TKey>
{
    private static readonly FunctionSignature Shape = FunctionShape.Of(typeof(SortListBy<T, TKey>));
    private static readonly IComparer<TKey> Order = typeof(TKey) == typeof(string)
        ? (IComparer<TKey>)(object)StringComparer.Ordinal : Comparer<TKey>.Default;

    [return: Port("result")]
    public static ScriptList<T> Run(ScriptContextBase ctx, ScriptList<T>? list, ScriptFunctionRef? function, bool descending = false)
    {
        var items = list != null ? ListCalls.Copy(list) : Array.Empty<T>();
        if (ListCalls.Open(ctx, function, Shape, list) is not { } call)
            return ListCalls.Made(ctx, items);
        var keys = new TKey?[items.Length];
        for (int i = 0; i < items.Length; i++)
        {
            if (call.Call(new object?[] { items[i] }) is not { } given)
                return ListCalls.Made(ctx, items);
            keys[i] = ListCalls.As<TKey>(given);
        }
        var places = new int[items.Length];
        for (int i = 0; i < places.Length; i++)
            places[i] = i;
        Array.Sort(places, (a, b) =>
        {
            int by = Order.Compare(keys[a], keys[b]);
            return by != 0 ? (descending ? -by : by) : a.CompareTo(b);
        });
        var sorted = new T[items.Length];
        for (int i = 0; i < sorted.Length; i++)
            sorted[i] = items[places[i]];
        return ListCalls.Made(ctx, sorted);
    }
}
