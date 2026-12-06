// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using LiteNetLib;

namespace Lumora.Nexus.Transport.LNL;

// one per socket, every peer's outbox on it spends from here. each outbox paces its own link but they all leave
// through the one home upload, so on their own ten guests each think they own it and the router queue fills with
// file bytes while movement and voice wait behind them
// live goes first and never waits here, a shared screen next, files only get what is left
// the budget follows the least delayed peer on the socket. its round trip only climbs when our own upload queues,
// the one place every peer's packets pass, so files back off before anyone notices
// files go to the peer with the least left first, the rest get what it cant use plus a trickle so nothing times out -xlinka
internal sealed class LNLUplink
{
    internal sealed class Member
    {
        public NetPeer Peer = null!;
        public long Rank = long.MaxValue;
        public double Since;
        public double ExcessMs = -1;
        public double ExcessAt = double.MinValue;
        public double WantedAt = double.MinValue;
        public double SentAt = double.MinValue;
        public double TrickleAt = double.MinValue;
    }

    private const double StartRate = 1024 * 1024;
    private const double Floor = 64 * 1024;
    private const double Ceiling = 2048.0 * 1024 * 1024;
    // credit banks no further than the message waiting, two chunks back to back is twice the wait for a pose behind them
    private const double BurstSeconds = 0.002;
    private const int MinBurst = 4 * 1024;
    // live may push the budget this far into debt, past that it still goes but stops counting
    private const double DebtSeconds = 0.25;
    private const double RoundMs = 100;
    // queue at our upload before files back off. a file chunk leaves as one burst and a live packet that lands behind
    // it waits for some of it, so on a thin line the bar rises with half a chunk's time or files back off for their
    // own size. never more, on a thin line live data is most of what goes out and files are the ones that wait -xlinka
    private const double BackOffMs = 10;
    private const int ChunkBytes = 33 * 1024;
    private const double ChunkShare = 0.5;
    private const double Backoff = 0.85;
    private const double StartupGain = 1.5;
    private const double RestartGain = 1.25;
    // past the first queue the rate creeps, an overshoot is a couple of ms of queue not a burst
    private const double GrowShare = 0.03;
    private const double MinGrow = 16 * 1024;
    // a sample older than this says nothing about now
    private const double FreshMs = 500;
    // an outbox that wanted the budget this recently still wants it, anything ranked after it waits
    private const double WantMs = 5;
    // one message per this often to a peer that isnt first, its transfer stays alive and its acks keep coming
    private const double TrickleMs = 1000;
    // bulk gone quiet this long starts a new turn
    private const double IdleMs = 2000;
    // and this long, the line may have changed, look for room again
    private const double ColdMs = 10000;

    private readonly object _lock = new();
    private readonly List<Member> _members = new();
    private double _rate = StartRate;
    private bool _startup = true;
    private double _startupGain = StartupGain;
    private double _tokens;
    private long _tokensAt = Stopwatch.GetTimestamp();
    private double _roundAt = -1;
    private long _roundSpent;
    private long _roundShared;
    private bool _roundLimited;
    private double _sharedAt = double.MinValue;
    private double _lastExcessAt;
    private double _lastQueue = -1;
    private double _queue = -1;
    private int _hold;
    private double _mediaWantedAt = double.MinValue;

    public double Rate { get { lock (_lock) return _rate; } }

    public double Queue { get { lock (_lock) return _queue; } }

    public int Backoffs { get; private set; }

    public Member Join(NetPeer peer)
    {
        var member = new Member { Peer = peer };
        lock (_lock)
            _members.Add(member);
        return member;
    }

    public void Leave(Member member)
    {
        lock (_lock)
            _members.Remove(member);
    }

    public void SetRank(Member member, long rank)
    {
        lock (_lock)
            member.Rank = rank;
    }

    // how far a peer's live round trip sits above its own least, per outbox sample
    public void ReportExcess(Member member, double excessMs, double nowMs)
    {
        lock (_lock)
        {
            member.ExcessMs = Math.Max(0, excessMs);
            member.ExcessAt = nowMs;
            Evaluate(nowMs);
        }
    }

    // live data never waits, it only leaves less for the rest
    public void SpendLive(int bytes, double nowMs)
    {
        lock (_lock)
        {
            Refill(nowMs, 0);
            _tokens = Math.Max(_tokens - bytes, -_rate * DebtSeconds);
            _roundSpent += bytes;
        }
    }

    public bool TryMedia(int bytes, double nowMs)
    {
        lock (_lock)
        {
            Refill(nowMs, bytes);
            if (_tokens <= 0)
            {
                _mediaWantedAt = nowMs;
                _roundLimited = true;
                return false;
            }
            Spend(bytes, nowMs);
            return true;
        }
    }

    public bool TryBulk(Member member, int bytes, double nowMs)
    {
        lock (_lock)
        {
            Refill(nowMs, bytes);
            if (nowMs - member.SentAt > IdleMs && nowMs - member.WantedAt > IdleMs)
                member.Since = nowMs;
            member.WantedAt = nowMs;
            if (nowMs - _mediaWantedAt < WantMs || Outranked(member, nowMs))
            {
                // waiting its turn still gets a chunk now and then whatever the budget says, on a thin line the first
                // peer drains every token the moment it lands and the rest would get nothing for minutes -xlinka
                if (nowMs - member.TrickleAt < TrickleMs)
                    return false;
                member.TrickleAt = nowMs;
                _tokens = Math.Max(_tokens - bytes, -_rate * DebtSeconds);
                _roundShared += bytes;
                _sharedAt = nowMs;
                member.SentAt = nowMs;
                return true;
            }
            if (_tokens <= 0)
            {
                _roundLimited = true;
                return false;
            }
            Spend(bytes, nowMs);
            member.SentAt = nowMs;
            return true;
        }
    }

    private void Spend(int bytes, double nowMs)
    {
        _tokens -= bytes;
        _roundSpent += bytes;
        _roundShared += bytes;
        _sharedAt = nowMs;
    }

    private bool Outranked(Member member, double nowMs)
    {
        foreach (var other in _members)
        {
            if (other == member || nowMs - other.WantedAt >= WantMs)
                continue;
            if (other.Rank < member.Rank || (other.Rank == member.Rank && other.Since < member.Since))
                return true;
        }
        return false;
    }

    private void Refill(double nowMs, int next)
    {
        long now = Stopwatch.GetTimestamp();
        _tokens += _rate * (now - _tokensAt) / Stopwatch.Frequency;
        _tokensAt = now;
        double burst = Math.Max(Math.Max(_rate * BurstSeconds, MinBurst), next);
        if (_tokens > burst)
            _tokens = burst;
        Evaluate(nowMs);
    }

    private void Evaluate(double nowMs)
    {
        if (_roundAt < 0)
        {
            _roundAt = nowMs;
            return;
        }
        double elapsed = nowMs - _roundAt;
        if (elapsed < RoundMs)
            return;
        double used = _roundSpent * 1000.0 / elapsed;
        double shared = _roundShared * 1000.0 / elapsed;
        // the budget held something back and most of it went out, a momentary empty bucket on a quiet round says
        // nothing about the line -xlinka
        bool limited = _roundLimited && used >= _rate * 0.8;
        _roundAt = nowMs;
        _roundSpent = 0;
        _roundShared = 0;
        _roundLimited = false;

        if (!_startup && nowMs - _sharedAt > ColdMs && shared > 0)
        {
            _startup = true;
            _startupGain = RestartGain;
        }

        // the least delayed peer heard from lately, a peer whose own line is slow sits above the rest and says
        // nothing about our upload -xlinka
        double least = double.MaxValue;
        double newest = double.MinValue;
        for (int i = _members.Count - 1; i >= 0; i--)
        {
            var m = _members[i];
            if (m.Peer.ConnectionState == ConnectionState.Disconnected)
            {
                _members.RemoveAt(i);
                continue;
            }
            if (nowMs - m.ExcessAt > FreshMs || m.ExcessMs < 0)
                continue;
            least = Math.Min(least, m.ExcessMs);
            newest = Math.Max(newest, m.ExcessAt);
        }
        if (least == double.MaxValue || newest <= _lastExcessAt)
            return;
        _lastExcessAt = newest;
        // two samples running, one high sample is as often a burst or a busy far end as a queue
        double queue = _lastQueue < 0 ? least : Math.Min(least, _lastQueue);
        _lastQueue = least;
        _queue = queue;

        double bar = Math.Max(BackOffMs, ChunkShare * ChunkBytes * 1000.0 / _rate);
        if (_hold > 0)
        {
            _hold--;
            return;
        }
        // a queue built by live data alone is nothing files can fix, cutting for it would starve them for no gain
        bool ours = shared >= used * 0.25;
        if (queue > bar && ours)
        {
            // from what actually went out, a rate far above it would take rounds to come down
            _rate = Math.Clamp(Math.Min(_rate, Math.Max(used, Floor)) * Backoff, Floor, Ceiling);
            _startup = false;
            Backoffs++;
            // let the queue drain before judging again
            _hold = 2;
            return;
        }
        if (_startup && queue > bar * 0.5 && ours)
        {
            _startup = false;
            _rate = Math.Clamp(_rate / _startupGain, Floor, Ceiling);
            return;
        }
        if (!limited || queue > bar * 0.5)
            return;
        _rate = Math.Clamp(_startup ? _rate * _startupGain : _rate + Math.Max(_rate * GrowShare, MinGrow), Floor, Ceiling);
    }
}
