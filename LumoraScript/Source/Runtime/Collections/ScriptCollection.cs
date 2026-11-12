// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Runtime.CompilerServices;

namespace Lumora.Script;

// lives in instance memory only, never saved, never synced
public abstract class ScriptCollection
{
    private readonly ScriptCollectionBudget _budget;

    protected ScriptCollection(ScriptCollectionBudget budget)
    {
        _budget = budget;
        budget.Track(this);
    }

    // size in bytes as the budget counts it
    public long Bytes { get; private set; }

    public abstract int Count { get; }

    internal ScriptCollectionBudget Budget => _budget;

    // every nested list or dictionary, for the budget's reachability count
    internal virtual void ReachInside(Action<ScriptCollection> reach)
    {
    }

    protected void Take(long bytes)
    {
        if (Count == ScriptCollectionBudget.WarnItems)
            _budget.Warn(ScriptWarning.CollectionItems, $"a list or dictionary past {ScriptCollectionBudget.WarnItems:N0} items");
        _budget.Take(bytes);
        Bytes += bytes;
    }

    // takes all the budget at once, for a collection built whole that never changes like JSON values
    protected void TakeWhole(long bytes)
    {
        _budget.Take(bytes);
        Bytes += bytes;
    }

    protected void Resize(long before, long after)
    {
        if (after > before)
            _budget.Take(after - before);
        else
            _budget.Give(before - after);
        Bytes += after - before;
    }

    protected void Give(long bytes)
    {
        _budget.Give(bytes);
        Bytes -= bytes;
    }

    // text is the only thing an item carries past its own size, a string's characters or a url's
    protected static long CostOf<T>(T item)
    {
        long cost = 16 + (typeof(T).IsValueType ? Unsafe.SizeOf<T>() : 0);
        if (item is string text)
            cost += 24 + 2L * text.Length;
        else if (item is Uri address)
            cost += 24 + 2L * address.OriginalString.Length;
        return cost;
    }

    protected static bool Nests<T>() => typeof(ScriptCollection).IsAssignableFrom(typeof(T));
}
