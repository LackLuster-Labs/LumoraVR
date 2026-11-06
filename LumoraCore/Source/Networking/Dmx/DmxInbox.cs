// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Collections.Generic;
using System.Diagnostics;

namespace Lumora.Core.Networking.Dmx;

// bound queued non-coalescible events between the port thread and world update - xlinka
internal sealed class DmxInbox<T> where T : struct
{
    private readonly Queue<T> _waiting = new();
    private readonly int _capacity;
    private readonly long _step;
    private long _due;

    public DmxInbox(int capacity, int perSecond)
    {
        _capacity = capacity;
        _step = Stopwatch.Frequency / perSecond;
    }

    // check first, so a flood costs no decoding once the queue is full
    public bool HasRoom
    {
        get
        {
            lock (_waiting)
                return _waiting.Count < _capacity;
        }
    }

    public bool Post(in T item)
    {
        lock (_waiting)
        {
            if (_waiting.Count >= _capacity)
                return false;
            _waiting.Enqueue(item);
            return true;
        }
    }

    // world thread, at most one per step
    public bool TryTake(long now, out T item)
    {
        item = default;
        if (now < _due)
            return false;
        lock (_waiting)
        {
            if (!_waiting.TryDequeue(out item))
                return false;
        }
        _due = now + _step;
        return true;
    }

    public void Clear()
    {
        lock (_waiting)
            _waiting.Clear();
    }
}
