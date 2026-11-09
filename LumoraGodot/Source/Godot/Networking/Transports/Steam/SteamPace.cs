// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.
#if GODOT_PC

using System;

namespace Lumora.Godot.Networking.Transports.Steam;

// Steam sends at exactly the given rate and a min/max range just sits at the min, fucking useless, so a fixed rate
// above the link floods it
// bottleneck = most delivered in a queued round, last ten such. link runs under it, every few rounds over -xlinka
internal sealed class SteamPace
{
    public const int Floor = 256 * 1024;
    public const int Ceiling = 96 * 1024 * 1024;
    public const double StartRate = 1024 * 1024;

    private const double StartGain = 1.3;
    private const double CruiseGain = 0.92;
    private const double ProbeGain = 1.12;
    private const double DrainGain = 0.7;
    private const int ProbeEvery = 8;
    private const int IdleRoundsBeforeRestart = 20;
    private const double MinRoundMs = 100;
    private const double MaxRoundMs = 400;

    private readonly double[] _rounds = new double[10];
    private int _roundCount;
    private double _bottleneck = StartRate;
    private double _roundStart = -1;
    private long _roundAcked;
    private long _roundUnreliable;
    private int _updates;
    private int _busyUpdates;
    private bool _startup = true;
    private double _startupBest;
    private int _flatRounds;
    private int _sinceProbe;
    private int _idleRounds;
    private double _gain = StartGain;
    private double _minPing = double.MaxValue;
    private double _minPingAt;
    // rounds since the ping last rose over its floor
    private const int CongestedRounds = 2;
    private int _sinceQueueing = int.MaxValue;
    private const int QueuedRoundsBeforeNewFloor = 3;
    private int _queuedRounds;

    public double Rate { get; private set; } = StartRate * StartGain;
    public double Bottleneck => _bottleneck;
    public bool Starting => _startup;

    public int LiveRate(bool bulkWaiting) => (int)(Congested && bulkWaiting ? Rate - BulkShare : Rate);

    // a ping rise alone doesn't mean live traffic needs the whole link. reserve it only while live data is waiting,
    // otherwise downloads get the spare capacity at the already reduced rate -xlinka
    public int BulkRate(double liveOutBytesPerSecond, bool liveWaiting = false)
        => (int)(Congested && liveWaiting ? BulkShare
            : System.Math.Max(Congested ? BulkShare : Floor, Rate - System.Math.Max(0, liveOutBytesPerSecond)));

    public bool Congested => _sinceQueueing <= CongestedRounds;

    private double BulkShare => System.Math.Min(Floor, Rate / 8);

    // totals so far, both channels. acked = reliable bytes the far end acknowledged, unreliableOut = unreliable bytes
    // sent to the wire, queued = bytes still waiting for the wire
    public void Update(double nowMs, long acked, long unreliableOut, long queued, int pingMs)
    {
        if (pingMs > 0 && (pingMs <= _minPing || nowMs - _minPingAt > 10000))
        {
            _minPing = pingMs;
            _minPingAt = nowMs;
        }
        if (_roundStart < 0)
        {
            _roundStart = nowMs;
            _roundAcked = acked;
            _roundUnreliable = unreliableOut;
            return;
        }
        _updates++;
        if (queued > System.Math.Max(8 * 1024, Rate * 0.005))
            _busyUpdates++;

        double roundMs = _minPing < double.MaxValue ? System.Math.Clamp(_minPing * 1.5, MinRoundMs, MaxRoundMs) : MinRoundMs;
        double elapsed = nowMs - _roundStart;
        if (elapsed < roundMs)
            return;

        // count reliable acked + unreliable sent, reliable alone reads voice and poses as slow and the rate sinks to
        // floor
        // unreliable bytes a full queue drops count too, the overstatement shows up as the ping rising -xlinka
        double delivered = (System.Math.Max(0, acked - _roundAcked) + System.Math.Max(0, unreliableOut - _roundUnreliable)) * 1000.0 / elapsed;
        bool busy = _busyUpdates * 2 >= _updates;
        _roundStart = nowMs;
        _roundAcked = acked;
        _roundUnreliable = unreliableOut;
        _updates = 0;
        _busyUpdates = 0;

        // a round with nothing waiting only delivered what it was given so its no evidence of what the link takes
        if (busy || delivered > _bottleneck)
        {
            _rounds[_roundCount++ % _rounds.Length] = delivered;
            double best = 0;
            int kept = System.Math.Min(_roundCount, _rounds.Length);
            for (int i = 0; i < kept; i++)
                best = System.Math.Max(best, _rounds[i]);
            _bottleneck = System.Math.Max(Floor, best);
        }

        if (!busy)
        {
            _idleRounds++;
        }
        else
        {
            if (_idleRounds >= IdleRoundsBeforeRestart && !_startup)
            {
                _startup = true;
                _flatRounds = 0;
                _startupBest = _bottleneck;
            }
            _idleRounds = 0;
        }

        // ping rising over its floor = the bottleneck queue filling, let it drain before it drops anything
        bool queueing = _minPing < double.MaxValue && pingMs > _minPing + System.Math.Max(10, _minPing * 0.2);
        // ping still up after a few lower-rate rounds isnt our queue so it sets the floor, else the rate keeps
        // draining -xlinka
        _queuedRounds = queueing ? _queuedRounds + 1 : 0;
        if (_queuedRounds > QueuedRoundsBeforeNewFloor)
        {
            _minPing = pingMs;
            _minPingAt = nowMs;
            _queuedRounds = 0;
            queueing = false;
        }
        _sinceQueueing = queueing ? 0 : _sinceQueueing == int.MaxValue ? int.MaxValue : _sinceQueueing + 1;
        if (_startup)
        {
            if (queueing)
            {
                _startup = false;
            }
            else if (busy)
            {
                if (_bottleneck >= _startupBest * 1.15)
                {
                    _startupBest = _bottleneck;
                    _flatRounds = 0;
                }
                else if (++_flatRounds >= 2)
                {
                    _startup = false;
                }
            }
            _gain = _startup ? StartGain : DrainGain;
            _sinceProbe = 0;
        }
        else if (queueing)
        {
            _gain = DrainGain;
            _sinceProbe = 0;
        }
        else if (++_sinceProbe >= ProbeEvery && busy)
        {
            _gain = ProbeGain;
            _sinceProbe = -1;
        }
        else
        {
            _gain = _sinceProbe == 0 ? DrainGain : CruiseGain;
        }

        Rate = System.Math.Clamp(_bottleneck * _gain, Floor, Ceiling);
    }
}
#endif
