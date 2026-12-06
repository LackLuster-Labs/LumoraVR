// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Runtime.CompilerServices;

namespace Lumora.Core.Networking.Streams;

// ONE CLOCK PER PERSON. every smoothed stream of one sender plays the same moment of that sender's clock, so a body,
// the legs its animation sends, its fingers and face never come apart on separate lags. samples carry the sender's
// world time, the clock runs far enough behind the newest that the next is always in before it is needed, and gets
// onto a new lag by easing its own pace, never by a jump - xlinka
internal sealed class StreamPlayout
{
    private static readonly ConditionalWeakTable<User, StreamPlayout> All = new();

    public static StreamPlayout For(User user) => All.GetValue(user, _ => new StreamPlayout());

    // never further behind the newest sample than this
    private const double MostLag = 0.3;
    // a late arrival keeps the lag up, seconds of lag let go a second after it
    private const double LagFade = 0.05;
    // a sample this much later than the lag is a hitch, a stalled frame here or a burst of the link, and only moves the
    // lag once samples keep landing that late for a while, a sender whose clock fell behind on a long frame of its own
    private const double SpikeAbove = 0.1;
    private const double SpikeLasts = 0.06;
    // pace while easing onto a new lag. a body slowing a little is hard to see, one hurrying is not
    private const double MostSlower = 0.25;
    private const double MostFaster = 0.1;
    private const double Catch = 4.0;
    // further off than this the clock is somewhere else, a restarted sender or a long hold here, and jumps
    private const double Snap = 0.3;

    private double _need = double.NaN;
    private double _notedAt;
    private double _spikeSince = double.NaN;
    private double _newest = double.NaN;
    private double _play = double.NaN;
    private double _playedAt;
    // this machine's frame, smoothed. a sample landing just after a frame starts is only played from the next one, so
    // the clock stays a frame further back than the lag alone says
    private double _step = 1.0 / 60.0;
    private ulong _frame = ulong.MaxValue;
    private ulong _jumped = ulong.MaxValue;
    // sender times of the last few teleports, the body's other streams step across them too - xlinka
    private readonly double[] _cuts = { double.NaN, double.NaN, double.NaN, double.NaN };
    private int _nextCut;

    // SYNC THREAD
    public void Cut(double time)
    {
        _cuts[_nextCut] = time;
        _nextCut = (_nextCut + 1) & 3;
    }

    // WORLD THREAD
    public bool CutBetween(double from, double to)
    {
        foreach (double cut in _cuts)
            if (cut > from && cut <= to)
                return true;
        return false;
    }

    // WORLD THREAD. a stream of this sender stepped over a teleport on this frame, its chains carry across it - xlinka
    public void Jumped(ulong frame) => _jumped = frame;

    public static bool JumpedOn(User user, ulong frame) => All.TryGetValue(user, out var playout) && playout._jumped == frame;

    // SYNC THREAD, every sample a stream keeps. lag = arrival minus the sender's time on it, gap = sender seconds since
    // that stream's previous one, the time the next has to arrive in
    public void Note(double time, double arrived, double gap)
    {
        double lag = arrived - time;
        double need = lag + System.Math.Max(gap, 0.0);
        if (double.IsNaN(_need) || System.Math.Abs(need - _need) > 1.0)
        {
            _need = need;
            _newest = time;
            _play = double.NaN;
        }
        else
        {
            double faded = _need - LagFade * System.Math.Max(0.0, arrived - _notedAt);
            if (need - faded > SpikeAbove)
            {
                if (double.IsNaN(_spikeSince))
                    _spikeSince = arrived;
                if (arrived - _spikeSince < SpikeLasts)
                    need = faded;
            }
            else
            {
                _spikeSince = double.NaN;
            }
            _need = System.Math.Min(System.Math.Max(need, faded), lag + MostLag);
            if (time > _newest)
                _newest = time;
        }
        _notedAt = arrived;
    }

    // WORLD THREAD, the sender time to show this frame. the first stream to ask moves it, the rest read it
    public double Play(double now, ulong frame)
    {
        if (frame == _frame && !double.IsNaN(_play))
            return _play;
        _frame = frame;
        double dt = now - _playedAt;
        _playedAt = now;
        if (dt > 0.0 && dt < 0.1)
            _step += (dt - _step) * 0.1;
        double target = now - _need - _step;
        if (double.IsNaN(_play) || dt < 0.0 || dt > Snap || System.Math.Abs(target - _play - dt) > Snap)
        {
            _play = System.Math.Min(target, _newest);
            return _play;
        }
        _play += dt;
        _play += System.Math.Clamp((target - _play) * Catch, -MostSlower, MostFaster) * dt;
        // a sender that stopped sending stops the clock on its last sample, it carries on from there when it comes
        // back instead of playing catch up through what came in meanwhile
        if (_play > _newest)
            _play = _newest;
        return _play;
    }
}
