// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Collections.Generic;

namespace Lumora.Core.Networking.Udp;

// port thread to world update, latest value per key since last frame. the frame pays per changed key, not per
// datagram, never past the cap
public sealed class LatestByKey<TKey, TValue> where TKey : notnull
{
    private readonly object _lock = new();
    private readonly int _maxKeys;
    private Dictionary<TKey, TValue> _filling = new();
    private Dictionary<TKey, TValue> _draining = new();

    public LatestByKey(int maxKeys)
    {
        _maxKeys = maxKeys;
    }

    // false when full of other keys, this one drops until next frame
    public bool Put(TKey key, TValue value)
    {
        lock (_lock)
        {
            if (_filling.Count >= _maxKeys && !_filling.ContainsKey(key))
                return false;
            _filling[key] = value;
            return true;
        }
    }

    // world thread, returned dictionary is valid until the next call
    public Dictionary<TKey, TValue> Take()
    {
        lock (_lock)
        {
            var taken = _filling;
            _filling = _draining;
            _filling.Clear();
            _draining = taken;
            return taken;
        }
    }

    public void Clear()
    {
        lock (_lock)
            _filling.Clear();
    }
}
