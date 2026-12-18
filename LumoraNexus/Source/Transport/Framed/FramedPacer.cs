// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Diagnostics;
using System.Threading;

namespace Lumora.Nexus.Transport.Framed;

// target unacked bytes at 1.25 times measured delivery over the shortest RTT, clamped to MinWindow and MaxWindow, receiver acks every 32 KB - xlinka
// only let the minimum RTT estimate rise at most 25% per ten seconds or queue delay feeds back into the bloody estimate - xlinka
// thats the RTT limit, measured delivery can still change the window sooner - xlinka
// WITH THE VOICE LANE
// that rise was the leak. a ping under load waits behind the queue, so the least of them grew a quarter every ten
// seconds and the window with it, and a link through a node sat seconds deep with every voice frame at the back. the
// 128 KB floor alone was 200 ms on a 5 Mbit line. now the window is one round trip at the delivery rate plus a 10 ms
// queue and an ack's worth, the round trip comes from each ack against when its byte was written, and a least not
// seen for ten seconds gets checked by holding files back till the pipe is near empty and pinging through it.
// receivers ack every few ms of data, not every 32 KB, so what an ack holds back is small too - xlinka
internal sealed class FramedPacer
{
    public const int AckEvery = 32 * 1024;
    // a voice lane receiver also acks once this much has come and this long has passed
    public const int AckLeast = 2 * 1024;
    public const long AckMs = 4;
    private const long MinWindow = 128 * 1024;
    private const long StartWindow = 256 * 1024;
    private const long MaxWindow = 32L * 1024 * 1024;
    private const double Gain = 1.25;
    private const int RateSamples = 8;
    private const double MinSampleMs = 50;
    private static readonly long RttLifetimeTicks = Stopwatch.Frequency * 10;

    private static readonly bool Lane = VoiceLane.On;
    private const long LaneStartWindow = 64 * 1024;
    private const long LaneMinWindow = 8 * 1024;
    // standing queue files may keep, past one round trip at the delivery rate. a part of the rate, so links sharing
    // one home upload, a host handing an avatar to ten viewers, add up to the same 10 ms. the floors are per link and
    // kept small for that reason
    private const double QueueMs = 10;
    private const long QueueLeast = 2 * 1024;
    // while the rate still climbs, two round trips
    private const double StartupGain = 2;
    // the least round trip not seen again for this long gets checked
    private static readonly long CheckTicks = Stopwatch.Frequency * 10;
    // a check holds files at most this long before it pings anyway, and gives the answer this long
    private const double CheckHoldMs = 300;
    private const double CheckAnswerMs = 1000;
    // app limited this long and the next full window climbs from scratch
    private static readonly long RestartTicks = Stopwatch.Frequency;
    private const int Marks = 4096;

    private readonly object _gate = new();
    private readonly double[] _rates = new double[RateSamples];
    private int _nextRate;
    private double _maxRate;
    private long _acked;
    private long _sampleStartTicks;
    private long _sampleStartAcked;
    private long _sampleStartSent;
    private double _minRttMs = -1;
    private long _minRttTicks;
    private long _window = Lane ? LaneStartWindow : StartWindow;

    // voice lane, when each run of written bytes left, oldest first
    private readonly long[] _markTotal = new long[Marks];
    private readonly long[] _markTicks = new long[Marks];
    private int _markFirst;
    private int _markCount;
    private long _lastMarkTotal;
    private double _ackSpacing = AckEvery;
    private bool _startup = true;
    private double _startupBest;
    private int _startupFlat;
    private bool _limited;
    private long _idleSince;
    private long _confirmedTicks;
    private volatile bool _checking;
    private long _checkTicks;
    private long _pingTicks;
    private long _refillTicks;
    private double _periodTrip = double.MaxValue;
    private int _holdSamples;
    private const double StandingBackoff = 0.85;

    public long Acked => Interlocked.Read(ref _acked);

    public long Window => Interlocked.Read(ref _window);

    // files waiting while a check runs, live data and control frames still go
    public bool Checking => _checking;

    public long Allowance(long written)
    {
        if (!Lane)
            return Window - (written - Acked);
        if (_checking)
            return 0;
        long window = Window;
        long inFlight = written - Acked;
        // after a check the pipe is empty, the window refills over a round trip, not as one burst at the bottleneck
        long refill = Volatile.Read(ref _refillTicks);
        if (refill == 0)
            return window - inFlight;
        double since = (Stopwatch.GetTimestamp() - refill) * 1000.0 / Stopwatch.Frequency;
        double trip = Math.Max(_minRttMs, 1);
        if (since >= trip)
        {
            Volatile.Write(ref _refillTicks, 0);
            return window - inFlight;
        }
        return Math.Min(window, QueueLeast + (long)(window * since / trip)) - inFlight;
    }

    public void OnRtt(double ms) => OnRtt(ms, 0);

    // sentTicks = when the ping left, so the answer to a check's own ping is known
    public bool OnRtt(double ms, long sentTicks)
    {
        if (ms <= 0)
            return false;
        long now = Stopwatch.GetTimestamp();
        lock (_gate)
        {
            if (Lane)
            {
                if (_checking && _pingTicks != 0 && sentTicks >= _pingTicks)
                {
                    // the pipe was near empty, this is the path now whether it got longer or shorter
                    _minRttMs = ms;
                    _confirmedTicks = now;
                    Volatile.Write(ref _refillTicks, now);
                    _checking = false;
                    Recompute();
                    return true;
                }
                Sample(ms, now);
                Recompute();
                return false;
            }
            if (_minRttMs < 0 || ms <= _minRttMs)
            {
                _minRttMs = ms;
                _minRttTicks = now;
            }
            else if (now - _minRttTicks > RttLifetimeTicks)
            {
                _minRttMs = Math.Min(ms, _minRttMs * 1.25);
                _minRttTicks = now;
            }
            Recompute();
            return false;
        }
    }

    public bool OnAck(long total)
    {
        long now = Stopwatch.GetTimestamp();
        lock (_gate)
        {
            if (total <= _acked)
                return false;
            long sent = 0;
            if (Lane)
            {
                _ackSpacing += (total - _acked - _ackSpacing) * 0.125;
                double rtt = TripOf(total, now, out sent);
                if (rtt > 0)
                {
                    Sample(rtt, now);
                    _periodTrip = Math.Min(_periodTrip, rtt);
                }
            }
            Interlocked.Exchange(ref _acked, total);
            if (_sampleStartTicks == 0)
            {
                _sampleStartTicks = now;
                _sampleStartAcked = total;
                _sampleStartSent = sent;
                return true;
            }
            double elapsedMs = (now - _sampleStartTicks) * 1000.0 / Stopwatch.Frequency;
            if (elapsedMs >= Math.Max(MinSampleMs, _minRttMs))
            {
                // the longer of the ack span and the span the same bytes were written over, acks that bunch up behind
                // a busy reader read as a faster link than it is
                double spanMs = Lane && sent > 0 && _sampleStartSent > 0
                    ? Math.Max(elapsedMs, (sent - _sampleStartSent) * 1000.0 / Stopwatch.Frequency) : elapsedMs;
                _rates[_nextRate] = (total - _sampleStartAcked) * 1000.0 / spanMs;
                _nextRate = (_nextRate + 1) % RateSamples;
                if (Lane)
                    Standing(_rates[(_nextRate + RateSamples - 1) % RateSamples]);
                _maxRate = 0;
                foreach (double rate in _rates)
                    _maxRate = Math.Max(_maxRate, rate);
                _sampleStartTicks = now;
                _sampleStartAcked = total;
                _sampleStartSent = sent;
                if (Lane)
                    Climb(now);
                Recompute();
            }
            else if (Lane)
            {
                Recompute();
            }
            return true;
        }
    }

    // voice lane, the writer after each take. limited = files waited on the window
    public void OnWritten(long total, bool limited)
    {
        if (!Lane)
            return;
        long now = Stopwatch.GetTimestamp();
        lock (_gate)
        {
            if (limited)
                _limited = true;
            if (total <= _lastMarkTotal)
                return;
            _lastMarkTotal = total;
            // a full ring takes no more marks, acks past it give no sample rather than a short one
            if (_markCount == Marks)
                return;
            int at = (_markFirst + _markCount) % Marks;
            _markTotal[at] = total;
            _markTicks[at] = now;
            _markCount++;
        }
    }

    // voice lane, the writer before each take. true = ping now, the check's pipe is near empty
    public bool Tick(long inFlight)
    {
        if (!Lane)
            return false;
        long now = Stopwatch.GetTimestamp();
        lock (_gate)
        {
            if (!_checking)
            {
                if (_minRttMs <= 0 || _startup || now - _confirmedTicks < CheckTicks)
                    return false;
                _checking = true;
                _checkTicks = now;
                _pingTicks = 0;
            }
            if (_pingTicks == 0)
            {
                double held = (now - _checkTicks) * 1000.0 / Stopwatch.Frequency;
                if (inFlight > Math.Max(QueueLeast, _ackSpacing * 1.25) && held < CheckHoldMs)
                    return false;
                _pingTicks = now;
                return true;
            }
            // no answer, files go again and the next check comes round in ten seconds
            if ((now - _pingTicks) * 1000.0 / Stopwatch.Frequency > CheckAnswerMs)
            {
                _checking = false;
                _confirmedTicks = now;
                Volatile.Write(ref _refillTicks, now);
            }
            return false;
        }
    }

    // round trip of the byte this ack covers up to, from when it was written
    private double TripOf(long total, long now, out long sent)
    {
        sent = 0;
        while (_markCount > 0 && _markTotal[_markFirst] < total)
        {
            _markFirst = (_markFirst + 1) % Marks;
            _markCount--;
        }
        if (_markCount == 0)
            return -1;
        sent = _markTicks[_markFirst];
        return (now - sent) * 1000.0 / Stopwatch.Frequency;
    }

    private void Sample(double ms, long now)
    {
        if (_minRttMs < 0 || ms < _minRttMs)
        {
            _minRttMs = ms;
            _confirmedTicks = now;
            return;
        }
        // within the queue files may keep is the same path, a longer one shows past it and gets checked. a path a few
        // ms longer that hides in here only makes the window that much smaller, never deeper
        if (ms <= _minRttMs + Math.Max(2, _minRttMs * 0.1) + QueueMs)
            _confirmedTicks = now;
        // a queue building while the rate still climbs means the climb is over
        else if (_startup && ms > _minRttMs + Math.Max(2 * QueueMs, _minRttMs * 0.5))
            _startup = false;
    }

    // a queue still there at the least trip of a whole sample is more than files may keep. links sharing one upload
    // each count their own best moment as the rate and together they overfill it, so drop the samples that built it
    // and step under the last, then give it two samples to drain - xlinka
    private void Standing(double sample)
    {
        double least = _periodTrip;
        _periodTrip = double.MaxValue;
        if (_holdSamples > 0)
        {
            _holdSamples--;
            return;
        }
        if (_startup || _minRttMs <= 0 || least == double.MaxValue || _maxRate <= 0)
            return;
        double ackMs = _ackSpacing * 1000.0 / _maxRate;
        if (least - _minRttMs <= QueueMs * 2 + ackMs)
            return;
        Array.Clear(_rates);
        _rates[0] = Math.Min(sample, _maxRate) * StandingBackoff;
        _nextRate = 1;
        _holdSamples = 2;
    }

    private void Climb(long now)
    {
        bool limited = _limited;
        _limited = false;
        if (!limited)
        {
            if (_idleSince == 0)
                _idleSince = now;
            return;
        }
        if (_startup)
        {
            if (_maxRate >= _startupBest * 1.25)
            {
                _startupBest = _maxRate;
                _startupFlat = 0;
            }
            else if (++_startupFlat >= 3)
            {
                _startup = false;
            }
        }
        else if (_idleSince != 0 && now - _idleSince >= RestartTicks)
        {
            _startup = true;
            _startupBest = _maxRate;
            _startupFlat = 0;
        }
        _idleSince = 0;
    }

    private void Recompute()
    {
        if (_maxRate <= 0 || _minRttMs < 0)
            return;
        if (Lane)
        {
            double trip = _maxRate * Math.Max(_minRttMs, 1) / 1000.0 * (_startup ? StartupGain : 1);
            double queue = Math.Max(QueueLeast, _maxRate * QueueMs / 1000.0);
            Interlocked.Exchange(ref _window, Math.Clamp((long)(trip + queue + _ackSpacing), LaneMinWindow, MaxWindow));
            return;
        }
        long window = (long)(_maxRate * Math.Max(_minRttMs, 1) / 1000.0 * Gain);
        Interlocked.Exchange(ref _window, Math.Clamp(window, MinWindow, MaxWindow));
    }
}
