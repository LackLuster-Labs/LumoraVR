// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Collections.Generic;
using System.Diagnostics;

namespace Lumora.Core.Networking.Dmx;

// cap across targets using wall time so graphs cannot evade limits through addresses or world time scale - xlinka
internal sealed class DmxWindow
{
    private readonly Queue<long> _taken = new();
    private readonly int _most;
    private readonly double _seconds;

    public DmxWindow(int most, double seconds)
    {
        _most = most;
        _seconds = seconds;
    }

    public bool TryTake()
    {
        long now = Stopwatch.GetTimestamp();
        lock (_taken)
        {
            while (_taken.Count > 0 && Stopwatch.GetElapsedTime(_taken.Peek(), now).TotalSeconds >= _seconds)
                _taken.Dequeue();
            if (_taken.Count >= _most)
                return false;
            _taken.Enqueue(now);
            return true;
        }
    }
}
