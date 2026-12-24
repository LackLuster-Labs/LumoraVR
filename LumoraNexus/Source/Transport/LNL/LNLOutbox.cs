// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Buffers;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;
using LiteNetLib;

namespace Lumora.Nexus.Transport.LNL;

// bulk traffic gets paced so bursts at the bottleneck dont land ahead of poses and voice. backlog past the
// per channel window waits in LNL and handoffs go one at a time to keep channel order
// ack callbacks run under LNL receive locks so draining goes through the thread pool, never inline - xlinka
internal sealed class LNLOutbox
{
    private enum Kind : byte { Unreliable, Foreground, Background, Bulk, Media }

    private sealed class Ticket
    {
        public LNLOutbox Owner = null!;
        public int Bytes;
        public int Slot;
        public LNLPace.Stamp Stamp;
        public int Lane = -1;
        public int Packets;
        public bool Clean;
    }

    private struct Held
    {
        public byte[] Data;
        public int Length;
        public bool Pooled;
        public byte Channel;
        public DeliveryMethod Method;
        public Kind Kind;
    }

    private const double UnreliableQueueSeconds = 0.05;
    private const int MinUnreliableQueue = 16 * 1024;
    // media goes after every kind of sync, bulk too, and never pushes the rate into debt, so sync never waits behind
    // it. a link that cannot carry it drops the oldest past this much of its rate, the viewer sees loss and asks for
    // less - xlinka
    private const double MediaQueueSeconds = 0.1;
    private const int MinMediaQueue = 32 * 1024;
    // how far live data may push the rate into debt before waiting, and how much an idle link banks for bulk
    private const double LiveDebtSeconds = 0.25;
    private const int MinLiveDebt = 256 * 1024;
    private const double BulkBurstSeconds = 0.002;
    // bulk is charged 1/0.9 of its size so it runs the link slightly under capacity
    // the bottleneck queue then drains between pacer probes and never sits in front of live data
    private const double BulkCost = 1.0 / 0.9;
    // max bulk packets LNL can hold unsent. its one send thread walks every channel in turn, cheers LNL
    // so a pose or voice frame waits for any bulk ahead in that pass, this cap keeps a pass short
    private const int MaxQueuedBulkPackets = 48;
    // Start with the default channel window and grow from measured delivery to one RTT plus headroom, capped at the wide window. - xlinka
    // Leave excess in LNL's queue where session coalescing can reduce a slow peer's backlog. - xlinka
    private const int LiveStartPackets = NetConstants.DefaultWindowSize;
    // the far end acks on its next update, see LNLPace.AckDelayMs
    private const double LiveAckDelayMs = 15;
    private const double LiveStartupGain = 2.0;
    private const double LiveGain = 1.5;
    private const double LiveBackoff = 0.85;
    // most a window may open per sample, double while starting and a quarter after. acks that bunch up, a far end
    // short of cpu or a burst after a stall, read as a faster link than it is
    private const double LiveStartupStep = 2.0;
    private const double LiveStep = 1.25;
    // RTT growth above the minimum indicates queue buildup. Once it exceeds the bounded threshold below, use one delivered RTT without the normal gain to reduce delay imposed on other peers. - xlinka
    private const double LiveQueueShare = 0.25;
    private const double LiveQueueFloorMs = 10;
    private const double LiveQueueCapMs = 30;
    private const double LiveTripEpochMs = 10000;
    private const double MinLiveSampleMs = 30;

    private readonly NetPeer _peer;
    private readonly NetManager _manager;
    private readonly LinkEmulator? _emulator;
    private readonly LNLUplink? _uplink;
    private readonly LNLUplink.Member? _member;
    private readonly LNLPace _pace = new();
    private readonly LNLSendTally.Counts _tally;
    private readonly LNLLanes _lanes = new();
    private readonly object _wire = new();
    private readonly object _gate = new();
    private readonly Queue<Held> _unreliable = new();
    private readonly Queue<Held> _foreground = new();
    private readonly Queue<Held> _background = new();
    private readonly Queue<Held> _bulk = new();
    private readonly Queue<Held> _media = new();
    private readonly List<(Held Held, Ticket? Ticket)> _handoffs = new();
    private readonly Stack<Ticket> _spareTickets = new();
    private readonly long[] _undelivered = new long[LNLLanes.Channels * 2];
    private long _charged;
    private long _undeliveredTotal;
    private long _unreliableQueued;
    private long _liveQueued;
    private long _bulkQueued;
    private long _mediaQueued;
    private long _droppedMedia;
    // the live round trip says a queue is building on this link, media waits till it clears. a link with no reliable
    // traffic to measure it by lets media go again after MediaQueueingMs
    private bool _liveQueueing;
    private double _liveQueueingAt;
    private const double MediaQueueingMs = 500;
    // unspent rate budget. live sends can push it below zero, bulk waits for it to recover
    private double _tokens;
    private long _tokensAt;
    private int _bulkParked;
    private double _now;
    private long _sentBytes;
    private long _droppedUnreliable;
    private int _pumpQueued;
    private readonly WaitCallback _pumpCallback;
    private int _liveWindow = LiveStartPackets;
    // delivery rates of recent windows that were full, newest over the oldest
    private readonly double[] _liveRates = new double[8];
    private int _liveRateCount;
    private bool _liveStartup = true;
    private double _liveBest;
    private int _liveFlat;
    private int _liveBackoffs;
    private double _liveSampleAt = -1;
    private long _liveAckedAt;
    private bool _liveLimited;
    private long _liveTripTicksAt;
    private long _liveTripsAt;
    private double _liveTripMin = double.MaxValue;
    private double _liveTripEpochMin = double.MaxValue;
    private double _liveTripLastEpochMin = double.MaxValue;
    private double _liveTripEpochAt;

    public LNLOutbox(NetPeer peer, NetManager manager, LinkEmulator? emulator = null, LNLUplink? uplink = null)
    {
        _peer = peer;
        _manager = manager;
        _emulator = emulator;
        _uplink = uplink;
        _member = uplink?.Join(peer);
        _tally = LNLSendTally.For(peer);
        _pumpCallback = _ => { Volatile.Write(ref _pumpQueued, 0); Pump(); };
        _tokensAt = Stopwatch.GetTimestamp();
        for (byte channel = 0; channel < LNLLanes.LiveChannels; channel++)
            _peer.LimitSendWindow(channel, _liveWindow);
    }

    public ulong SentBytes => (ulong)Interlocked.Read(ref _sentBytes);

    public long DroppedUnreliable => Interlocked.Read(ref _droppedUnreliable);

    public long DroppedMedia => Interlocked.Read(ref _droppedMedia);

    // file bytes held here waiting for the upload, not yet handed to LNL
    public long BulkBacklogBytes => Interlocked.Read(ref _bulkQueued);

    // a file piece goes to LNL whole and out as one burst, a voice frame behind it at the bottleneck waits that long.
    // 8 ms of the slower of this link and the shared upload, at least 4 KB - xlinka
    private const double PieceSeconds = 0.008;
    private const int LeastPiece = 4 * 1024;

    public int BulkPieceBytes
    {
        get
        {
            if (!VoiceLane.On)
                return int.MaxValue;
            double rate = _pace.SendRate;
            if (_uplink != null)
                rate = Math.Min(rate, _uplink.Rate);
            return (int)Math.Clamp(rate * PieceSeconds, LeastPiece, int.MaxValue) / 1024 * 1024;
        }
    }

    // file data this peer still has coming, the socket serves the least first
    public void RankBulk(long bytesLeft)
    {
        if (_member != null)
            _uplink!.SetRank(_member, bytesLeft);
    }

    // the link is gone, its share of the socket goes with it
    public void Close()
    {
        if (_member != null)
            _uplink!.Leave(_member);
    }

    public long ReliablePackets => _tally.Sent;

    public long Resent => _tally.Resent;

    // everything queued here, all kinds, in packets
    public int HeldPackets
        => (int)Math.Min(int.MaxValue, (Interlocked.Read(ref _liveQueued) + Interlocked.Read(ref _bulkQueued) + Interlocked.Read(ref _mediaQueued) + LNLLanes.PacketBytes - 1) / LNLLanes.PacketBytes);

    // what the next live message waits behind, live data held here plus what LNL holds unsent on the live channels
    // bulk left out, its paced under live data and never blocks it
    public long LiveBacklogBytes
        => Interlocked.Read(ref _liveQueued) + (long)LNLLanes.QueuedLive(_peer) * LNLLanes.PacketBytes + (_emulator?.QueuedBytes ?? 0);

    public void Send(byte[] data, int length, bool reliable, bool background)
    {
        byte channel = (byte)(background ? 1 : 0);
        if (!reliable && _peer.GetMaxSinglePacketSize(DeliveryMethod.Sequenced) >= length)
        {
            Pump(new Held { Data = data, Length = length, Channel = channel, Method = DeliveryMethod.Sequenced, Kind = Kind.Unreliable });
            return;
        }
        // unreliable data too big for one packet goes reliable unordered
        var method = reliable ? DeliveryMethod.ReliableOrdered : DeliveryMethod.ReliableUnordered;
        Pump(new Held { Data = data, Length = length, Channel = channel, Method = method, Kind = background ? Kind.Background : Kind.Foreground });
    }

    public void SendBulk(byte[] data, int length)
        => Pump(new Held { Data = data, Length = length, Kind = Kind.Bulk });

    // unsequenced, a late piece is the receivers to sort out and must not drop a newer pose on channel 0 or be dropped
    // by one. a piece too big for one packet goes as plain unreliable data
    public void SendMedia(byte[] data, int length)
    {
        if (_peer.GetMaxSinglePacketSize(DeliveryMethod.Unreliable) < length)
        {
            Send(data, length, reliable: false, background: false);
            return;
        }
        Pump(new Held { Data = data, Length = length, Channel = 0, Method = DeliveryMethod.Unreliable, Kind = Kind.Media });
    }

    // called from LNL's delivery callback for every reliable send the outbox made
    public static void Delivered(object? userData)
    {
        if (userData is Ticket ticket)
            ticket.Owner.OnDelivered(ticket);
    }

    // call at least once a frame so unreliable data waiting on budget goes out when budget returns
    public void Pump() => Pump(null);

    // the frame's own pump. a send on another thread holds the wire while LNL cuts a big message into packets, 35-112 ms
    // on a host passing an arriving avatar on, and the frame sat waiting the whole time for a pump that thread had just
    // run. skipped while the wire is held, the same queues drain in the same order on the next pump - xlinka
    public void PumpFromFrame()
    {
        if (!Monitor.TryEnter(_wire))
            return;
        try
        {
            Pump(null);
        }
        finally
        {
            Monitor.Exit(_wire);
        }
    }

    private void Pump(Held? incoming)
    {
        if (_peer.ConnectionState != ConnectionState.Connected)
            return;
        bool sent;
        bool widened;
        lock (_wire)
        {
            lock (_gate)
            {
                _now = NowMs();
                // LNL's ping stands in for the round trip until a small message comes back
                if (_pace.MinRttMs < 0)
                    _pace.SeedRtt(_peer.RoundTripTime, _now);
                var stats = _peer.Statistics;
                _pace.Tick(_now, stats.BytesSent, stats.PacketsReceived, _undeliveredTotal - _charged);
                widened = SizeLiveWindow();
                Refill();
                if (incoming is { } held)
                    Accept(held);
                Drain();
            }
            sent = _handoffs.Count > 0;
            foreach (var (held, ticket) in _handoffs)
                HandOff(held, ticket);
            _handoffs.Clear();
        }
        if (sent || widened)
            _manager.TriggerUpdate();
    }

    // true when it opened further, LNL then has queued packets it may send now
    private bool SizeLiveWindow()
    {
        if (_pace.Backoffs != _liveBackoffs)
        {
            _liveBackoffs = _pace.Backoffs;
            _liveStartup = false;
            for (int i = 0; i < _liveRates.Length; i++)
                _liveRates[i] *= LiveBackoff;
        }
        double feedback = _liveTripMin < double.MaxValue ? _liveTripMin
            : (_pace.MinRttMs > 0 ? _pace.MinRttMs : 100) + LiveAckDelayMs;
        long acked = 0, tripTicks = 0, trips = 0;
        for (byte channel = 0; channel < LNLLanes.LiveChannels; channel++)
        {
            acked += _peer.GetAckedBytes(channel);
            _peer.GetAckTrips(channel, out long ticks, out long count);
            tripTicks += ticks;
            trips += count;
        }
        if (_liveSampleAt < 0)
        {
            _liveSampleAt = _now;
            _liveAckedAt = acked;
            _liveTripTicksAt = tripTicks;
            _liveTripsAt = trips;
            return false;
        }
        double elapsed = _now - _liveSampleAt;
        if (elapsed < Math.Max(MinLiveSampleMs, feedback))
            return false;
        double rate = (acked - _liveAckedAt) * 1000.0 / elapsed;
        double trip = trips > _liveTripsAt ? (tripTicks - _liveTripTicksAt) / (double)(trips - _liveTripsAt) / TimeSpan.TicksPerMillisecond : -1;
        bool limited = _liveLimited;
        _liveSampleAt = _now;
        _liveAckedAt = acked;
        _liveTripTicksAt = tripTicks;
        _liveTripsAt = trips;
        _liveLimited = false;
        bool queueing = false;
        if (trip > 0)
        {
            if (_now - _liveTripEpochAt >= LiveTripEpochMs)
            {
                _liveTripLastEpochMin = _liveTripEpochMin;
                _liveTripEpochMin = double.MaxValue;
                _liveTripEpochAt = _now;
            }
            _liveTripEpochMin = Math.Min(_liveTripEpochMin, trip);
            _liveTripMin = Math.Min(_liveTripEpochMin, _liveTripLastEpochMin);
            queueing = trip > _liveTripMin + Math.Clamp(_liveTripMin * LiveQueueShare, LiveQueueFloorMs, LiveQueueCapMs);
            _liveQueueing = queueing;
            _liveQueueingAt = _now;
            if (_member != null)
                _uplink!.ReportExcess(_member, trip - _liveTripMin, _now);
        }
        // a window that never filled says nothing about the link
        if (!limited || rate <= 0)
            return false;

        _liveRates[_liveRateCount++ % _liveRates.Length] = rate;
        double best = 0;
        for (int i = 0; i < Math.Min(_liveRateCount, _liveRates.Length); i++)
            best = Math.Max(best, _liveRates[i]);
        if (queueing)
            _liveStartup = false;
        if (_liveStartup)
        {
            if (best >= _liveBest * 1.25)
            {
                _liveBest = best;
                _liveFlat = 0;
            }
            else if (++_liveFlat >= 3)
            {
                _liveStartup = false;
            }
        }
        double gain = queueing ? 1.0 : _liveStartup ? LiveStartupGain : LiveGain;
        double want = Math.Min(gain * best * feedback / 1000.0 / LNLLanes.PacketBytes, _liveWindow * (_liveStartup ? LiveStartupStep : LiveStep));
        int packets = (int)Math.Clamp(want, LiveStartPackets, NetConstants.WideWindowSize);
        if (packets == _liveWindow)
            return false;
        bool wider = packets > _liveWindow;
        _liveWindow = packets;
        for (byte channel = 0; channel < LNLLanes.LiveChannels; channel++)
            _peer.LimitSendWindow(channel, packets);
        // charged is what fits the windows, it follows the new size
        _charged = 0;
        for (int slot = 0; slot < _undelivered.Length; slot++)
            _charged += Math.Min(_undelivered[slot], SlotCap(slot));
        return wider;
    }

    // sent right away if nothing of its kind is queued and the budget has room, else copied and queued
    private void Accept(Held held)
    {
        var queue = QueueFor(held.Kind);
        bool syncWaits = held.Kind == Kind.Media && !MediaMayGo();
        if (queue.Count == 0 && !syncWaits && TryTake(ref held))
            return;
        var copy = ArrayPool<byte>.Shared.Rent(held.Length);
        Buffer.BlockCopy(held.Data, 0, copy, 0, held.Length);
        held.Data = copy;
        held.Pooled = true;
        queue.Enqueue(held);
        if (held.Kind == Kind.Bulk)
        {
            Interlocked.Add(ref _bulkQueued, held.Length);
            return;
        }
        if (held.Kind == Kind.Media)
        {
            Interlocked.Add(ref _mediaQueued, held.Length);
            double mediaLimit = Math.Max(MinMediaQueue, Math.Max(_pace.SendRate, _uplink?.Rate ?? 0) * MediaQueueSeconds);
            while (Interlocked.Read(ref _mediaQueued) > mediaLimit && _media.Count > 1)
            {
                var old = _media.Dequeue();
                Interlocked.Add(ref _mediaQueued, -old.Length);
                Interlocked.Increment(ref _droppedMedia);
                ArrayPool<byte>.Shared.Return(old.Data);
            }
            return;
        }
        Interlocked.Add(ref _liveQueued, held.Length);
        if (held.Kind != Kind.Unreliable)
            return;
        _unreliableQueued += held.Length;
        // drop oldest first, a pose or voice frame that waited this long is already stale
        double limit = Math.Max(MinUnreliableQueue, _pace.SendRate * UnreliableQueueSeconds);
        while (_unreliableQueued > limit && _unreliable.Count > 1)
        {
            var old = _unreliable.Dequeue();
            _unreliableQueued -= old.Length;
            Interlocked.Add(ref _liveQueued, -old.Length);
            Interlocked.Increment(ref _droppedUnreliable);
            ArrayPool<byte>.Shared.Return(old.Data);
        }
    }

    private void Drain()
    {
        DrainQueue(_unreliable);
        DrainQueue(_foreground);
        DrainQueue(_background);
        // a shared screen before files, a frame late is a frame lost and a file only arrives a bit later
        if (MediaMayGo())
            DrainQueue(_media);
        DrainQueue(_bulk);
        // live waiting in LNL for its window counts too
        bool liveWaits = LNLLanes.QueuedLive(_peer) > 0;
        if (liveWaits)
            _liveLimited = true;
        if (_unreliable.Count > 0 || _foreground.Count > 0 || _background.Count > 0 || _media.Count > 0 || _bulk.Count > 0
            || _charged * 5 >= _pace.Window * 4 || liveWaits)
            _pace.MarkBusy();
        if (_bulk.Count > 0)
            _pace.MarkBulkWaiting();
        // bulk or media held back for the rate or LNL's queue may have no ack coming to push it, so park it on the waker
        if ((_bulk.Count > 0 || _media.Count > 0) && Interlocked.Exchange(ref _bulkParked, 1) == 0)
            Waker.Park(this);
    }

    private void DrainQueue(Queue<Held> queue)
    {
        while (queue.Count > 0)
        {
            var held = queue.Peek();
            if (!TryTake(ref held))
                return;
            queue.Dequeue();
            if (held.Kind == Kind.Bulk)
            {
                Interlocked.Add(ref _bulkQueued, -held.Length);
                continue;
            }
            if (held.Kind == Kind.Media)
            {
                Interlocked.Add(ref _mediaQueued, -held.Length);
                continue;
            }
            Interlocked.Add(ref _liveQueued, -held.Length);
            if (held.Kind == Kind.Unreliable)
                _unreliableQueued -= held.Length;
        }
    }

    // media only takes a link sync leaves idle, nothing of sync queued here or held by LNL for its window and no queue
    // building on the link by the live round trip - xlinka
    private bool MediaMayGo()
        => _unreliable.Count == 0 && _foreground.Count == 0 && _background.Count == 0
           && !(_liveQueueing && _now - _liveQueueingAt < MediaQueueingMs) && LNLLanes.QueuedLive(_peer) == 0;

    // spends the message's budget and queues it for LNL, or leaves it queued here
    private bool TryTake(ref Held held)
    {
        bool live = held.Kind != Kind.Bulk && held.Kind != Kind.Media;
        // a shared screen on a socket budget goes by that budget. this link's own rate only learns from acks and a
        // screen gets none, so it sat at whatever the last backoff left and clipped every keyframe -xlinka
        bool socketMedia = held.Kind == Kind.Media && _uplink != null;
        if (live ? _tokens <= -Math.Max(MinLiveDebt, _pace.SendRate * LiveDebtSeconds) : !socketMedia && _tokens <= 0)
            return false;
        if (socketMedia && !_uplink!.TryMedia(held.Length, _now))
            return false;
        if (held.Kind is Kind.Unreliable or Kind.Media)
        {
            if (held.Kind == Kind.Unreliable)
                _uplink?.SpendLive(held.Length, _now);
            // files on this link still wait for it, live data never does
            if (socketMedia)
                _tokens = Math.Max(_tokens - held.Length, Math.Min(_tokens, 0));
            else
                _tokens -= held.Length;
            _pace.OnUnreliableSent(held.Length, _now);
            _handoffs.Add((held, null));
            return true;
        }

        int lane = -1, packets = 0;
        if (held.Kind == Kind.Bulk)
        {
            if (LNLLanes.QueuedBulk(_peer) > MaxQueuedBulkPackets)
                return false;
            lane = _lanes.Choose(_peer, held.Length, out held.Channel, out held.Method, out packets);
        }
        int slot = held.Channel * 2 + (held.Method == DeliveryMethod.ReliableOrdered ? 1 : 0);
        long cap = SlotCap(slot);
        long before = Math.Min(_undelivered[slot], cap);
        long after = Math.Min(_undelivered[slot] + held.Length, cap);
        // bulk stays inside the window, live counts toward it but is never held by it
        // a message bigger than the whole window still goes alone
        if (!live && after > before && _charged > 0 && _charged + (after - before) > _pace.Window)
        {
            if (lane >= 0)
                _lanes.Release(lane, packets);
            return false;
        }
        if (live)
            _uplink?.SpendLive(held.Length, _now);
        else if (_member != null && !_uplink!.TryBulk(_member, held.Length, _now))
        {
            if (lane >= 0)
                _lanes.Release(lane, packets);
            return false;
        }
        _tokens -= live ? held.Length : held.Length * BulkCost;
        bool clean = _undelivered[slot] == 0 && held.Length <= cap;
        _undelivered[slot] += held.Length;
        _undeliveredTotal += held.Length;
        _charged += after - before;
        var ticket = _spareTickets.Count > 0 ? _spareTickets.Pop() : new Ticket { Owner = this };
        ticket.Bytes = held.Length;
        ticket.Slot = slot;
        ticket.Lane = lane;
        ticket.Packets = packets;
        ticket.Clean = clean;
        ticket.Stamp = _pace.OnSent(held.Length, cap, _now);
        _handoffs.Add((held, ticket));
        return true;
    }

    private void HandOff(Held held, Ticket? ticket)
    {
        Interlocked.Add(ref _sentBytes, held.Length);
        if (_emulator != null)
        {
            var copy = held.Data.AsSpan(0, held.Length).ToArray();
            if (held.Pooled)
                ArrayPool<byte>.Shared.Return(held.Data);
            _emulator.Send(copy.Length, droppable: ticket == null, () =>
            {
                if (_peer.ConnectionState != ConnectionState.Connected)
                    return;
                Write(copy, copy.Length, held.Channel, held.Method, ticket);
                _manager.TriggerUpdate();
            });
            return;
        }
        Write(held.Data, held.Length, held.Channel, held.Method, ticket);
        if (held.Pooled)
            ArrayPool<byte>.Shared.Return(held.Data);
    }

    private void Write(byte[] data, int length, byte channel, DeliveryMethod method, Ticket? ticket)
    {
        if (ticket == null)
        {
            _peer.Send(data, 0, length, channel, method);
            return;
        }
        _peer.SendWithDeliveryEvent(data, 0, length, channel, method, ticket);
    }

    private void OnDelivered(Ticket ticket)
    {
        lock (_gate)
        {
            long cap = SlotCap(ticket.Slot);
            long before = Math.Min(_undelivered[ticket.Slot], cap);
            _undeliveredTotal -= Math.Min(_undelivered[ticket.Slot], ticket.Bytes);
            _undelivered[ticket.Slot] = Math.Max(0, _undelivered[ticket.Slot] - ticket.Bytes);
            long after = Math.Min(_undelivered[ticket.Slot], cap);
            _charged = Math.Max(0, _charged - (before - after));
            _pace.OnDelivered(ticket.Stamp, ticket.Bytes, ticket.Clean, NowMs());
            if (ticket.Lane >= 0)
                _lanes.Release(ticket.Lane, ticket.Packets);
            ticket.Lane = -1;
            _spareTickets.Push(ticket);
        }
        // LNL calls this inside its own locks ffs so spend the freed window from the thread pool, never inline
        if (Interlocked.Exchange(ref _pumpQueued, 1) == 0)
            ThreadPool.UnsafeQueueUserWorkItem(_pumpCallback, null);
    }

    private void Refill()
    {
        long now = Stopwatch.GetTimestamp();
        double rate = _pace.SendRate;
        _tokens += rate * (now - _tokensAt) / Stopwatch.Frequency;
        _tokensAt = now;
        double burst = rate * BulkBurstSeconds;
        // a 1 ms sleep can eat a whole bloody scheduler tick so capping credit at 2 ms makes throughput and bandwidth
        // probes read low
        if (_bulk.TryPeek(out var next))
            burst = Math.Max(burst, next.Length * BulkCost);
        if (_tokens > burst)
            _tokens = burst;
    }

    private static class Waker
    {
        private static readonly System.Collections.Concurrent.ConcurrentQueue<LNLOutbox> _parked = new();
        private static readonly AutoResetEvent _signal = new(false);

        static Waker()
        {
            new Thread(Run) { Name = "LNLBulkPace", IsBackground = true, Priority = ThreadPriority.AboveNormal }.Start();
        }

        public static void Park(LNLOutbox outbox)
        {
            _parked.Enqueue(outbox);
            _signal.Set();
        }

        private static void Run()
        {
            var due = new List<LNLOutbox>();
            while (true)
            {
                if (_parked.IsEmpty)
                    _signal.WaitOne();
                Thread.Sleep(1);
                while (_parked.TryDequeue(out var outbox))
                    due.Add(outbox);
                foreach (var outbox in due)
                {
                    Volatile.Write(ref outbox._bulkParked, 0);
                    try { outbox.Pump(); }
                    catch { }
                }
                due.Clear();
            }
        }
    }

    // bytes LNL can have in flight on a slot, channel and order
    private long SlotCap(int slot)
        => (long)(slot / 2 < LNLLanes.LiveChannels ? _liveWindow : LNLLanes.WindowPackets(slot / 2)) * LNLLanes.PacketBytes;

    private Queue<Held> QueueFor(Kind kind) => kind switch
    {
        Kind.Unreliable => _unreliable,
        Kind.Foreground => _foreground,
        Kind.Background => _background,
        Kind.Media => _media,
        _ => _bulk,
    };

    private static double NowMs() => Stopwatch.GetTimestamp() * 1000.0 / Stopwatch.Frequency;
}
