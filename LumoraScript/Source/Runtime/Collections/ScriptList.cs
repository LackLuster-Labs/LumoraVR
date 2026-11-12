// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;

namespace Lumora.Script;

// trims storage after losing most items, so nothing stays held outside the budget
public sealed class ScriptList<T> : ScriptCollection, IScriptBoxedList
{
    private static readonly bool HoldsCollections = Nests<T>();

    private readonly List<T> _items = new();

    public ScriptList(ScriptCollectionBudget budget) : base(budget)
    {
    }

    public override int Count => _items.Count;

    public IReadOnlyList<T> Items => _items;

    public T? Get(int index) => (uint)index < (uint)_items.Count ? _items[index] : default;

    public void Add(T item)
    {
        Take(CostOf(item));
        _items.Add(item);
    }

    public bool Insert(int index, T item)
    {
        if ((uint)index > (uint)_items.Count)
            return false;
        Take(CostOf(item));
        _items.Insert(index, item);
        return true;
    }

    public bool Set(int index, T item)
    {
        if ((uint)index >= (uint)_items.Count)
            return false;
        Resize(CostOf(_items[index]), CostOf(item));
        _items[index] = item;
        return true;
    }

    public bool RemoveAt(int index)
    {
        if ((uint)index >= (uint)_items.Count)
            return false;
        Give(CostOf(_items[index]));
        _items.RemoveAt(index);
        Shrink();
        return true;
    }

    public bool Remove(T item)
    {
        int index = IndexOf(item);
        return index >= 0 && RemoveAt(index);
    }

    // two passes however many match, one to count and one to remove
    public int RemoveAll(T item)
    {
        var comparer = EqualityComparer<T>.Default;
        long bytes = 0;
        foreach (var existing in _items)
        {
            if (comparer.Equals(existing, item))
                bytes += CostOf(existing);
        }
        if (bytes == 0)
            return 0;
        int removed = _items.RemoveAll(existing => comparer.Equals(existing, item));
        Give(bytes);
        Shrink();
        return removed;
    }

    public void Clear()
    {
        Give(Bytes);
        _items.Clear();
        _items.Capacity = 0;
    }

    public int IndexOf(T item) => _items.IndexOf(item);

    // stable, so every machine lands on the same list
    public void Sort(IComparer<T> order, bool descending)
    {
        var kept = new (T Item, int At)[_items.Count];
        for (int i = 0; i < kept.Length; i++)
            kept[i] = (_items[i], i);
        Array.Sort(kept, (a, b) =>
        {
            int by = order.Compare(a.Item, b.Item);
            return by != 0 ? (descending ? -by : by) : a.At.CompareTo(b.At);
        });
        for (int i = 0; i < kept.Length; i++)
            _items[i] = kept[i].Item;
    }

    public bool Contains(T item) => _items.Contains(item);

    IEnumerable<object?> IScriptBoxedList.BoxedItems()
    {
        foreach (var item in _items)
            yield return item;
    }

    void IScriptBoxedList.AddBoxed(object? item) => Add(item is T typed ? typed : default!);

    internal override void ReachInside(Action<ScriptCollection> reach)
    {
        if (!HoldsCollections)
            return;
        foreach (var item in _items)
        {
            if (item is ScriptCollection collection)
                reach(collection);
        }
    }

    private void Shrink()
    {
        if (_items.Capacity > 64 && _items.Count < _items.Capacity / 4)
            _items.Capacity = _items.Count * 2;
    }
}
