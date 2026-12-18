// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;

namespace Lumora.Nexus.Transport.LNL;

// Rate uses the best of eight busy rounds, counting acknowledged reliable and sent unreliable bytes. - xlinka
// Reduce for queue delay, retransmits or delayed small messages. LNL's loss counter includes all unacknowledged packets and is unsuitable. - xlinka
// Probe one round in eight at 25% above rate, followed by 25% below. - xlinka
internal sealed class LNLPace
{
    public struct Stamp
    {
        public double SentAt;
        public long Delivered;
        public double DeliveredAt;
        public double FirstSentAt;
        // what LNL can have in flight on the message's channel, a bigger message spans several round trips
        public long Window;
    }

    // with the voice lane a link starts at 256 KB/s and doubles from there. 1 MB/s at twice gain was three times a
    // 5 Mbit line, the first file on it filled the line's buffer and dropped voice for a second - xlinka
    private static readonly double StartRate = VoiceLane.On ? 256 * 1024 : 1024 * 1024;
    private const double Floor = 64 * 1024;
    private const double Ceiling = 2048.0 * 1024 * 1024;
    private const long MinWindow = 64 * 1024;
    private const long MaxWindow = 64L * 1024 * 1024;
    private const double StartupGain = 2.0;
    private const double Backoff = 0.85;
    private const double ReliableFloorShare = 0.15;
    private const int Samples = 8;
    private static readonly double[] Cycle = { 1.25, 0.75, 1, 1, 1, 1, 1, 1 };
    private const double MinRoundMs = 30;
    private const double MaxRoundMs = 500;
    // min RTT is the least of this 10s epoch and the last one, so a route that got longer gets picked up
    private const double RttEpochMs = 10000;
    // far end acks on its next update, up to 15 ms after a packet lands, see LNLLanes.Configure
    // sends that follow acks land just after one and wait the full delay
    private const double AckDelayMs = 15;
    // standing queue limit = shortest round trip + ack wait + this share of it, floor to cap
    // floor is for a near link where a busy machine answers slower than the round trip
    private const double QueueShare = 0.25;
    private const double QueueFloorMs = 10;
    private const double QueueCapMs = 25;
    // LNL header bytes per packet, acks included
    // wire bytes past what a round handed over plus headers, ResendShare and ResendSlack count as resends
    private const int PacketOverhead = 12;
    private const int FragmentBytes = LNLLanes.PacketBytes - 10;
    private const double ResendShare = 0.03;
    private const long ResendSlack = 4096;
    // LNL resends after this plus ~2x RTT, its ResendFixedDelay
    private const double ResendDelayMs = 25;

    // min RTT only from single-packet messages, a bigger one's RTT includes its own wire time
    private const int RttSampleBytes = 1200;

    private readonly double[] _samples = new double[Samples];
    private int _sampleCount;
    private double _rate = StartRate;
    private bool _startup = true;
    private double _startupBest;
    private int _flatRounds;
    private int _drainRounds;
    private int _resendRounds;

    private double _minRtt = -1;
    private double _epochMin = double.MaxValue;
    private double _lastEpochMin = double.MaxValue;
    private double _epochStart;
    private double _roundMinRtt = double.MaxValue;

    private double _roundStart = -1;
    private long _roundUnreliable;
    private long _roundHanded;
    private long _roundPackets;
    private long _roundWire;
    private long _roundReceived;
    private double _roundBest;
    private bool _roundBusy;
    private int _roundSmall;
    private int _roundLate;
    private double _unreliableRate;
    private int _cycle;

    private long _delivered;
    private double _deliveredAt;
    private double _firstSentAt;
    private double _lumpAt = double.MinValue;
    private long _roundMaxMessage;
    private long _lastMaxMessage;
    private int _inFlight;
    private long _unreliable;
    private long _handed;
    private long _packets;

    public LNLPace()
    {
        // keep the start rate until busy rounds have measured the link, or startup opens on one lone sample
        _samples[0] = StartRate;
        _sampleCount = 1;
    }

    public double MinRttMs => _minRtt;

    // times the rate backed off for a queue or resends, the outbox shrinks its live window with it
    public int Backoffs { get; private set; }

    private double Gain => _drain ? DrainGain : _startup ? StartupGain : Cycle[_cycle];

    // VOICE LANE STARTUP
    // doubling found the line full only at the end of a round, by then a round's worth sat queued and the line's buffer
    // overflowed. queued messages running for half a round trip end the climb at once and the next rounds run at half
    // till the queue is gone, so the first file on a link costs voice a few tens of ms, not a second. two in a row was
    // too few, a far end busy for a moment acked two late and the climb stopped at half the line - xlinka
    private static readonly bool Lane = VoiceLane.On;
    private const double DrainGain = 0.5;
    private const int MostDrainRounds = 2;
    private const int QueuedToEnd = 4;
    private bool _drain;
    private int _drainLeft;
    private int _queuedRun;
    private double _queuedSince;

    private void WatchQueue(double queuedMs, double nowMs)
    {
        if (_drain)
        {
            if (queuedMs < QueueFloorMs * 0.5)
                _drain = false;
            return;
        }
        if (!_startup)
            return;
        if (queuedMs <= QueueFloorMs)
        {
            _queuedRun = 0;
            return;
        }
        if (_queuedRun++ == 0)
            _queuedSince = nowMs;
        if (_queuedRun < QueuedToEnd || nowMs - _queuedSince < Math.Max(QueueFloorMs * 2, _minRtt * 0.5))
            return;
        _startup = false;
        _drain = true;
        _drainLeft = MostDrainRounds;
        _queuedRun = 0;
    }

    // ms a send waits for its ack when nothing is queued
    private double FeedbackMs => (_minRtt > 0 ? _minRtt : 100) + AckDelayMs;

    // bytes/s the outbox may send, all kinds together
    public double SendRate => _rate * Gain;

    // a message only gets acked once all of it is through so the window holds one message more than the link
    // or the link sits idle while the last of each message comes back
    public long Window
    {
        get
        {
            double reliableRate = Math.Max(_rate * ReliableFloorShare, _rate - _unreliableRate);
            long message = Math.Max(_roundMaxMessage, _lastMaxMessage);
            return Math.Clamp((long)(Gain * (reliableRate * FeedbackMs / 1000.0 + message)), MinWindow, MaxWindow);
        }
    }

    public void SeedRtt(double ms, double nowMs)
    {
        if (ms > 0 && _minRtt < 0)
        {
            _minRtt = ms;
            _epochMin = ms;
            _epochStart = nowMs;
        }
    }

    public void OnUnreliableSent(int bytes, double nowMs)
    {
        _unreliable += bytes;
        _packets++;
        _delivered += bytes;
        _deliveredAt = nowMs;
    }

    public Stamp OnSent(int bytes, long window, double nowMs)
    {
        if (_inFlight == 0)
        {
            _firstSentAt = nowMs;
            _deliveredAt = nowMs;
        }
        _inFlight++;
        _handed += bytes;
        _roundMaxMessage = Math.Max(_roundMaxMessage, Math.Min(bytes, window));
        _packets += 1 + (bytes - 1) / FragmentBytes;
        return new Stamp { SentAt = nowMs, Delivered = _delivered, DeliveredAt = _deliveredAt, FirstSentAt = _firstSentAt, Window = window };
    }

    // clean = the message had its channel to itself so its RTT is the links, not a wait behind others
    public void OnDelivered(in Stamp stamp, int bytes, bool clean, double nowMs)
    {
        _delivered += bytes;
        _deliveredAt = nowMs;
        _firstSentAt = stamp.SentAt;
        if (_inFlight > 0)
            _inFlight--;

        double rtt = nowMs - stamp.SentAt;
        // a message spanning several round trips or waiting on a resend lands all at once long after it left
        // counted into a send out at the time it would read as a speed burst
        if (bytes > stamp.Window || rtt > FeedbackMs * 2 + bytes * 1000.0 / _rate)
            _lumpAt = nowMs;
        if (clean && rtt > 0)
        {
            double trip = rtt;
            if (bytes <= RttSampleBytes)
            {
                OnRtt(rtt, nowMs);
                _roundSmall++;
                if (_minRtt > 0 && rtt > _minRtt * 2 + ResendDelayMs)
                    _roundLate++;
            }
            else
            {
                trip = Math.Max(0, rtt - bytes * 1000.0 / _rate);
                _roundMinRtt = Math.Min(_roundMinRtt, trip);
            }
            if (Lane && _minRtt > 0)
                WatchQueue(trip - _minRtt - AckDelayMs, nowMs);
        }

        // longer of send span and ack span, a clump of acks landing together isnt a burst of speed
        double interval = Math.Max(stamp.SentAt - stamp.FirstSentAt, nowMs - stamp.DeliveredAt);
        if (interval <= 0 || (_minRtt > 0 && interval < _minRtt) || _lumpAt >= stamp.DeliveredAt)
            return;
        double sample = (_delivered - stamp.Delivered) * 1000.0 / interval;
        if (sample > _roundBest)
            _roundBest = sample;
    }

    private void OnRtt(double rttMs, double nowMs)
    {
        if (rttMs < _roundMinRtt)
            _roundMinRtt = rttMs;
        if (nowMs - _epochStart >= RttEpochMs)
        {
            if (_epochMin < double.MaxValue)
                _lastEpochMin = _epochMin;
            _epochMin = double.MaxValue;
            _epochStart = nowMs;
        }
        _epochMin = Math.Min(_epochMin, rttMs);
        _minRtt = Math.Min(_epochMin, _lastEpochMin);
    }

    // something waited on the budget this round
    public void MarkBusy() => _roundBusy = true;

    // files waited on the rate this round. with the voice lane only such a round can end the climb, a link carrying
    // voice and poses alone went flat at its 256 KB/s start and the first file after crawled up from there - xlinka
    public void MarkBulkWaiting() => _roundBulk = true;

    private bool _roundBulk;
    private double _lastBulkMs = double.MinValue / 2;
    private const double RestartMs = 1000;

    // wireSent and received = LNL's running counts for this peer. heldBack = bytes LNL holds unsent because their
    // channel window is full
    public void Tick(double nowMs, long wireSent, long received, long heldBack)
    {
        if (_roundStart < 0)
        {
            StartRound(nowMs, wireSent, received, heldBack);
            return;
        }
        double elapsed = nowMs - _roundStart;
        if (elapsed < Math.Clamp(FeedbackMs * 1.25, MinRoundMs, MaxRoundMs))
            return;

        _unreliableRate = (_unreliable - _roundUnreliable) * 1000.0 / elapsed;
        // a send's sample spans the next round, so an unreliable-only probe shows up in what the round itself sent
        double sample = Math.Max(_roundBest, _unreliableRate);
        bool busy = _roundBusy;
        bool bulkRound = _roundBulk;
        long handed = _handed + _unreliable - heldBack - _roundHanded;
        long expected = handed + PacketOverhead * (_packets - _roundPackets + received - _roundReceived);
        long wire = wireSent - _roundWire;
        // only a round sent at the rate itself shows a standing queue, the probe round builds one and the next drains it
        bool steady = _startup || Cycle[_cycle] == 1;
        bool queueing = steady && _minRtt > 0 && _roundMinRtt < double.MaxValue && _roundMinRtt > _minRtt + Math.Clamp(_minRtt * QueueShare, QueueFloorMs, QueueCapMs) + AckDelayMs;
        // two rounds running, one round is as often a stall on either machine as a queue that overflowed
        _resendRounds = busy && handed > 0 && wire - expected > expected * ResendShare + ResendSlack ? _resendRounds + 1 : 0;
        // one late small message is normal path loss. two or more, or a quarter of them, means a rate cap
        bool capped = _roundLate >= 2 || (_roundLate > 0 && _roundLate * 4 >= _roundSmall);
        bool overflowed = _resendRounds >= 2 || capped;
        StartRound(nowMs, wireSent, received, heldBack);
        if (!_startup)
            _cycle = (_cycle + 1) % Cycle.Length;
        if (_drain && --_drainLeft <= 0)
            _drain = false;

        if (_drainRounds > 0)
        {
            _drainRounds--;
        }
        // only a round that had more to send than the rate let out can blame the rate. an idle link that sees one
        // late ack from a busy far end or one lost packet kept cutting a rate nothing was using, so a guest's link sat
        // at the floor and the first file or shared screen it sent crawled out at 64 KB/s -xlinka
        else if ((queueing || overflowed) && busy)
        {
            // back off, drop the samples that built the queue, let it drain before judging again
            // LNL's resends from one overflow trickle in over a couple of rounds
            _rate = Math.Max(Floor, _rate * Backoff);
            Backoffs++;
            Array.Clear(_samples);
            _samples[0] = _rate;
            _sampleCount = 1;
            _startup = false;
            _drainRounds = 2;
            _resendRounds = 0;
            return;
        }
        if (sample <= 0 || (!busy && sample <= _rate))
            return;

        _samples[_sampleCount++ % Samples] = sample;
        double best = 0;
        for (int i = 0; i < Math.Min(_sampleCount, Samples); i++)
            best = Math.Max(best, _samples[i]);
        _rate = Math.Clamp(best, Floor, Ceiling);

        // rounds of voice and poses alone wear the rate down to what they carry, so files after a quiet second climb
        // again from there instead of creeping up a quarter per eight rounds
        if (Lane && bulkRound)
        {
            if (!_startup && !_drain && nowMs - _lastBulkMs >= RestartMs)
            {
                _startup = true;
                _startupBest = _rate;
                _flatRounds = 0;
            }
            _lastBulkMs = nowMs;
        }
        if (_startup && busy && (!Lane || bulkRound))
        {
            if (_rate >= _startupBest * 1.25)
            {
                _startupBest = _rate;
                _flatRounds = 0;
            }
            else if (++_flatRounds >= 3)
            {
                _startup = false;
            }
        }
    }

    private void StartRound(double nowMs, long wireSent, long received, long heldBack)
    {
        _roundStart = nowMs;
        _roundUnreliable = _unreliable;
        _roundHanded = _handed + _unreliable - heldBack;
        _roundPackets = _packets;
        _roundWire = wireSent;
        _roundReceived = received;
        _roundBest = 0;
        _roundBusy = false;
        _roundBulk = false;
        _roundSmall = 0;
        _roundLate = 0;
        _lastMaxMessage = _roundMaxMessage;
        _roundMaxMessage = 0;
        _roundMinRtt = double.MaxValue;
    }
}
