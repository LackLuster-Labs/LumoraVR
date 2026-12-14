// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Diagnostics;

namespace Lumora.Core;

// Anchor to UTC once, then advance monotonically. The first authority sample applies at once; later corrections slew without wall-clock jumps. - xlinka
public sealed class SessionClock
{
    // anchored to UTC once then a monotonic timer, wall clock magnitude without the wall clock jumps
    private static readonly double TimestampToSeconds = 1.0 / Stopwatch.Frequency;
    private readonly double _utcAnchorSeconds = DateTime.UtcNow.Ticks / (double)TimeSpan.TicksPerSecond;
    private readonly long _startTimestamp = Stopwatch.GetTimestamp();

    // slew dont step, a phase jump snaps spinners and skips animation frames
    // below 1.0 so the corrected clock stays monotonic while catching up -xlinka
    private const double MaxSlewRate = 0.2;

    private const double MaxAcceptedRoundTrip = 2.0;

    private const double AcquireInterval = 0.25;
    private const int AcquireProbes = 4;

    // seconds between probes once acquired, drift between machines is parts per million
    private const double SteadyInterval = 5.0;

    private readonly object _sampleLock = new();
    private double _targetOffset;
    private bool _hasSample;
    private bool _offsetAcquired;
    private double _bestRoundTrip = double.MaxValue;
    private double _lastRoundTrip;
    private double _nextProbeAt;
    private int _probesSent;

    // update thread only, written by Advance
    private double _appliedOffset;

    // uncorrected
    public double LocalSeconds => _utcAnchorSeconds + (Stopwatch.GetTimestamp() - _startTimestamp) * TimestampToSeconds;

    // monotonic and continuous once acquired except the first authority sample which lands whole, nothing earlier
    // is worth being continuous with
    public double SessionSeconds => LocalSeconds + _appliedOffset;

    // false on the authority and solo, the local reading IS the session reading there
    public bool IsSynchronized
    {
        get { lock (_sampleLock) { return _offsetAcquired; } }
    }

    // diagnostics only
    public double Offset => _appliedOffset;

    // seconds, diagnostics only
    public double LastRoundTrip
    {
        get { lock (_sampleLock) { return _lastRoundTrip; } }
    }

    // seconds, half the quickest round trip plus remaining slew
    // zero on the authority, solo, or before any request. -1 while a request has no reply -xlinka
    public double EstimatedError
    {
        get
        {
            lock (_sampleLock)
            {
                if (!_hasSample)
                    return _probesSent > 0 ? -1.0 : 0.0;
                return _bestRoundTrip * 0.5 + System.Math.Abs(_targetOffset - _appliedOffset);
            }
        }
    }

    internal void Advance(double delta)
    {
        double target;
        bool landWhole;
        lock (_sampleLock)
        {
            if (!_hasSample)
                return;
            target = _targetOffset;
            landWhole = !_offsetAcquired;
            _offsetAcquired = true;
        }

        if (landWhole)
        {
            _appliedOffset = target;
            return;
        }

        double error = target - _appliedOffset;
        double step = MaxSlewRate * (delta > 0 ? delta : 0);
        if (error > step)
            error = step;
        else if (error < -step)
            error = -step;
        _appliedOffset += error;
    }

    // called from the network loop, on a peer with an authority to probe
    public bool TryTakeProbe(out double stamp)
    {
        double now = LocalSeconds;
        lock (_sampleLock)
        {
            if (now < _nextProbeAt)
            {
                stamp = 0;
                return false;
            }
            _probesSent++;
            _nextProbeAt = now + (_probesSent < AcquireProbes ? AcquireInterval : SteadyInterval);
        }
        stamp = now;
        return true;
    }

    public void ReceiveReply(double sentStamp, double authoritySeconds)
    {
        double now = LocalSeconds;
        double roundTrip = now - sentStamp;

        // negative round trip = not our stamp. a huge one = the probe queued behind something on a reliable channel,
        // its midpoint is a guess
        if (!double.IsFinite(roundTrip) || !double.IsFinite(authoritySeconds)
            || roundTrip < 0 || roundTrip > MaxAcceptedRoundTrip)
            return;

        lock (_sampleLock)
        {
            if (_hasSample && roundTrip > _bestRoundTrip * 1.5 + 0.005)
            {
                _bestRoundTrip *= 1.05;
                return;
            }
            if (roundTrip < _bestRoundTrip)
                _bestRoundTrip = roundTrip;
            _lastRoundTrip = roundTrip;

            double offset = authoritySeconds + roundTrip * 0.5 - now;
            _targetOffset = _hasSample ? _targetOffset + (offset - _targetOffset) * 0.25 : offset;
            _hasSample = true;
        }
    }

    // WIRE FORMAT
    // at most two doubles on the control channel. Echo the probe stamp so the authority needs
    // no per-peer clock state and late replies fail the sender's round-trip check - xlinka

    public static byte[] EncodeProbe(double stamp)
    {
        var payload = new byte[8];
        BitConverter.TryWriteBytes(payload.AsSpan(0, 8), stamp);
        return payload;
    }

    public static bool TryDecodeProbe(byte[]? payload, out double stamp)
    {
        if (payload is not { Length: 8 })
        {
            stamp = 0;
            return false;
        }
        stamp = BitConverter.ToDouble(payload, 0);
        return true;
    }

    public static byte[] EncodeReply(double stamp, double authoritySeconds)
    {
        var payload = new byte[16];
        BitConverter.TryWriteBytes(payload.AsSpan(0, 8), stamp);
        BitConverter.TryWriteBytes(payload.AsSpan(8, 8), authoritySeconds);
        return payload;
    }

    public static bool TryDecodeReply(byte[]? payload, out double stamp, out double authoritySeconds)
    {
        if (payload is not { Length: 16 })
        {
            stamp = 0;
            authoritySeconds = 0;
            return false;
        }
        stamp = BitConverter.ToDouble(payload, 0);
        authoritySeconds = BitConverter.ToDouble(payload, 8);
        return true;
    }
}
