// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Diagnostics;

namespace Lumora.Core.Networking.Udp;

// packets and bytes per second, clock refill, bursts up to one second's worth
internal sealed class UdpBudget
{
    private readonly object _lock = new();
    private readonly double _packetsPerSecond;
    private readonly double _bytesPerSecond;
    private double _packets;
    private double _bytes;
    private long _stamp = Stopwatch.GetTimestamp();

    public UdpBudget(double packetsPerSecond, double bytesPerSecond)
    {
        _packetsPerSecond = packetsPerSecond;
        _bytesPerSecond = bytesPerSecond;
        _packets = packetsPerSecond;
        _bytes = bytesPerSecond;
    }

    public bool TryTake(int bytes)
    {
        lock (_lock)
        {
            long now = Stopwatch.GetTimestamp();
            double seconds = (now - _stamp) / (double)Stopwatch.Frequency;
            _stamp = now;
            _packets = System.Math.Min(_packetsPerSecond, _packets + seconds * _packetsPerSecond);
            _bytes = System.Math.Min(_bytesPerSecond, _bytes + seconds * _bytesPerSecond);
            if (_packets < 1d || _bytes < bytes)
                return false;
            _packets -= 1d;
            _bytes -= bytes;
            return true;
        }
    }
}
