// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;

namespace Lumora.Script;

// character code order so every machine sorts text the same
[Node("Data/Lists/Sort", Description = "Puts the items in order, smallest first, or largest first with descending. Text goes by character code; ignoreCase only matters for text. Items with no order, such as slots or vectors, leave it as it is and fail.",
    Keywords = "order, arrange, alphabetical, rank, reverse sort")]
public sealed class ListSort<T> : ActionNode
{
    private static readonly IComparer<T>? Order = MakeOrder(false);
    private static readonly IComparer<T>? OrderIgnoringCase = MakeOrder(true);

    private static IComparer<T>? MakeOrder(bool ignoreCase)
    {
        if (typeof(T) == typeof(string))
            return (IComparer<T>)(object)(ignoreCase ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);
        return typeof(IComparable<T>).IsAssignableFrom(typeof(T)) || typeof(IComparable).IsAssignableFrom(typeof(T)) ? Comparer<T>.Default : null;
    }

    public static void Run(ScriptContextBase ctx, ScriptList<T>? list, bool descending = false, bool ignoreCase = false)
    {
        if (list == null)
        {
            ctx.Fail("no list");
            return;
        }
        var order = ignoreCase ? OrderIgnoringCase : Order;
        if (order == null)
        {
            ctx.Fail($"{typeof(T).Name} has no order to sort by");
            return;
        }
        list.Sort(order, descending);
    }
}
