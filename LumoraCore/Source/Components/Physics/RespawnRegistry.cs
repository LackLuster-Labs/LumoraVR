// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Collections.Generic;
using System.Runtime.CompilerServices;

namespace Lumora.Core.Components;

public sealed class RespawnRegistry
{
    private static readonly ConditionalWeakTable<World, RespawnRegistry> Registries = new();
    private readonly List<RespawnData> _items = new();

    // index of each entry in the list. a linear search per register and remove made 10k copies of one prop take
    // seconds to make and clear
    private readonly Dictionary<RespawnData, int> _index = new();

    private RespawnRegistry() { }

    public static RespawnRegistry? For(World? world)
        => world == null ? null : Registries.GetValue(world, static _ => new RespawnRegistry());

    public IReadOnlyList<RespawnData> Items
    {
        get { Prune(); return _items; }
    }

    internal void Register(RespawnData data)
    {
        if (data == null || _index.ContainsKey(data))
            return;
        _index[data] = _items.Count;
        _items.Add(data);
    }

    internal void Unregister(RespawnData data)
    {
        if (data != null && _index.TryGetValue(data, out int at))
            RemoveAt(at);
    }

    // swap-remove, the last entry fills the gap
    private void RemoveAt(int at)
    {
        _index.Remove(_items[at]);
        int last = _items.Count - 1;
        if (at != last)
        {
            var moved = _items[last];
            _items[at] = moved;
            _index[moved] = at;
        }
        _items.RemoveAt(last);
    }

    private void Prune()
    {
        for (int i = _items.Count - 1; i >= 0; i--)
        {
            var data = _items[i];
            if (data == null || data.IsDestroyed || data.Slot == null || data.Slot.IsDestroyed)
                RemoveAt(i);
        }
    }
}
