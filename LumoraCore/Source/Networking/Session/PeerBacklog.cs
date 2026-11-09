// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Collections.Generic;
using System.Diagnostics;

namespace Lumora.Core.Networking.Session;

internal sealed class PeerBacklog
{
    // behind once this many bytes are queued, or this many seconds at the drain rate if that's more
    private const long BehindFloorBytes = 96 * 1024;
    private const double BehindSeconds = 0.12;
    // caught up again below this with nothing owed
    private const long ClearFloorBytes = 24 * 1024;
    private const double ClearSeconds = 0.04;
    // min bytes of owed values a cycle sends once under the clear mark, so a link with no known rate still catches up
    private const long MinFlushBytes = 8 * 1024;
    // while behind owed values keep this share of drain whatever is queued, or must-arrive traffic freezes motion
    // share grows with the oldest owed values wait, late and coarse but never frozen -xlinka
    private const double MovingShare = 0.2;
    private const double MovingShareMax = 0.6;
    private const double OwedSecondsForMax = 1.0;
    private const long MinMovingBytes = 1024;

    private readonly Queue<(RefID Id, long Since)> _order = new();
    private readonly HashSet<RefID> _owed = new();
    private ulong _lastSent;
    private long _lastPending;
    private long _lastStamp;
    private double _drainRate;

    public bool Behind { get; private set; }
    public long Pending { get; private set; }
    public long PeakPending { get; private set; }
    public double DrainRate => _drainRate;
    public int OwedCount => _owed.Count;
    public int TimesBehind { get; private set; }

    // unspent FlushRoom this cycle, and whether a numbered delta reached the peer
    public long CycleRoom { get; set; }
    public bool Served { get; set; }

    // so much queued that more only ages in the queue
    public bool Full => Pending > BehindAt;

    private long BehindAt => System.Math.Max(BehindFloorBytes, (long)(_drainRate * BehindSeconds));
    private long ClearAt => System.Math.Max(ClearFloorBytes, (long)(_drainRate * ClearSeconds));

    // bytes of owed values this cycle may add, keeps the queue between the two marks
    public long FlushRoom
    {
        get
        {
            long target = (BehindAt + ClearAt) / 2;
            long room = target - Pending;
            if (Pending < ClearAt)
                room = System.Math.Max(room, MinFlushBytes);
            return System.Math.Max(0, room);
        }
    }

    // sent = every byte handed to the link so far. pending = what of that hasnt left yet
    public void Update(ulong sent, long pending, long timestamp)
    {
        double cycleSeconds = 0;
        if (_lastStamp != 0 && timestamp > _lastStamp)
        {
            double seconds = (timestamp - _lastStamp) / (double)Stopwatch.Frequency;
            cycleSeconds = System.Math.Min(seconds, 0.1);
            long drained = (long)(sent - _lastSent) - (pending - _lastPending);
            // an idle link only drains what its given, no signal of what it could take
            if (seconds > 0 && (pending > 0 || _lastPending > 0))
            {
                double rate = System.Math.Max(0, drained) / seconds;
                _drainRate = _drainRate <= 0 ? rate : _drainRate * 0.9 + rate * 0.1;
            }
        }
        _lastSent = sent;
        _lastPending = pending;
        _lastStamp = timestamp;

        Pending = pending;
        if (pending > PeakPending)
            PeakPending = pending;
        if (!Behind && pending > BehindAt)
        {
            Behind = true;
            TimesBehind++;
        }
        else if (Behind && pending < ClearAt && _owed.Count == 0)
        {
            Behind = false;
        }
        CycleRoom = FlushRoom;
        if (Behind && _owed.Count > 0)
        {
            double waited = OldestOwedSeconds(timestamp);
            double share = MovingShare + (MovingShareMax - MovingShare) * System.Math.Clamp(waited / OwedSecondsForMax, 0, 1);
            CycleRoom = System.Math.Max(CycleRoom, System.Math.Max(MinMovingBytes, (long)(_drainRate * cycleSeconds * share)));
        }
        Served = false;
    }

    public void Owe(RefID id)
    {
        if (_owed.Add(id))
            _order.Enqueue((id, Stopwatch.GetTimestamp()));
    }

    // peer already has something newer, it made the change itself
    public void Forgive(RefID id) => _owed.Remove(id);

    public bool TryTakeOwed(out RefID id)
    {
        while (_order.Count > 0)
        {
            id = _order.Dequeue().Id;
            if (_owed.Remove(id))
                return true;
        }
        id = default;
        return false;
    }

    // age of the oldest owed value
    private double OldestOwedSeconds(long timestamp)
    {
        while (_order.Count > 0 && !_owed.Contains(_order.Peek().Id))
            _order.Dequeue();
        return _order.Count > 0 ? System.Math.Max(0, timestamp - _order.Peek().Since) / (double)Stopwatch.Frequency : 0;
    }
}
