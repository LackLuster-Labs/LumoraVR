// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Collections.Generic;

namespace Lumora.Core.Components.Network;

// values by path then argument index. several on one index and the first enabled one sends
public abstract class OscHandler : HandledConnection
{
    protected readonly Dictionary<string, Dictionary<int, List<OscValueHandler>>> Values = new();

    protected virtual void ValuesChanged()
    {
    }

    internal void Register(string path, int index, OscValueHandler value)
    {
        if (!Values.TryGetValue(path, out var slots))
            Values.Add(path, slots = new Dictionary<int, List<OscValueHandler>>());
        if (!slots.TryGetValue(index, out var holders))
            slots.Add(index, holders = new List<OscValueHandler>(1));
        holders.Add(value);
        ValuesChanged();
    }

    internal void Unregister(string path, int index, OscValueHandler value)
    {
        if (!Values.TryGetValue(path, out var slots) || !slots.TryGetValue(index, out var holders) || !holders.Remove(value))
            return;
        if (holders.Count == 0)
            slots.Remove(index);
        if (slots.Count == 0)
            Values.Remove(path);
        ValuesChanged();
    }
}
