// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Core.Casting;

// reduce bitrate for queue growth and loss beyond parity coverage then recover slowly
// remember the last rate that queued to avoid refilling the same queue. a cut for loss alone says nothing about
// where the link fills, so only a queue sets that ceiling, and a ceiling not met again for a minute is forgotten - xlinka
public sealed class ScreenCastRate
{
    public const double EvaluateSeconds = 0.5;
    // a cut takes a report round trip to show, judging again before that cuts twice for one queue
    private const double SettleSeconds = 1.0;
    private const double HoldAfterCutSeconds = 2.0;
    // ms of standing queue over a viewer's own lowest lately, its median so a late burst stays under
    private const double QueueMs = 50;
    private const double DeepQueueMs = 150;
    private const double QuietQueueMs = 30;
    // loss the parity stops paying for itself at
    private const double HeavyLoss = 0.10;
    private const double SevereLoss = 0.25;
    // under this share of the last rate that queued the climb is quick, above it careful, far under it quicker still
    private const double NearCeiling = 0.85;
    private const double FarUnderCeiling = 0.5;
    // cuts this close together answer one queue, the rate before the first of them is the one that queued
    private const double EpisodeSeconds = 4.0;
    // near the ceiling a step only every couple of seconds, and for a while after a queue it stays a little under it.
    // probing back up every few seconds overflowed a full upload several times a minute
    private const double NearStepSeconds = 2.0;
    private const double NearStep = 0.03;
    private const double UnderCeilingSeconds = 10.0;
    private const double UnderCeiling = 0.95;
    // well past the ceiling with no queue, or a minute without one, the link has room again and the quick climb is back
    private const double PastCeiling = 1.1;
    private const double ForgetCeilingSeconds = 60.0;

    private readonly int _min;
    private readonly int _max;
    private double _lastCut = double.NegativeInfinity;
    private double _lastQueueCut = double.NegativeInfinity;
    private double _lastNearStep = double.NegativeInfinity;
    private double _ceiling;

    public ScreenCastRate(int start, int max)
    {
        _max = System.Math.Max(ScreenCastPreset.FloorBitrate, max);
        _min = System.Math.Min(ScreenCastPreset.FloorBitrate, _max);
        Current = System.Math.Clamp(start, _min, _max);
        _ceiling = _max;
    }

    public int Current { get; private set; }

    public int Cuts { get; private set; }

    // loss 0..1 of the newest half second and queue in ms, both of the viewer the rate follows. a frame the parity
    // could not rebuild is the parity's business and the sweep's, not a reason to stay down
    public int Evaluate(double now, double loss, double queueMs)
    {
        double rate = Current;
        bool settled = now - _lastCut >= SettleSeconds;
        if (now - _lastQueueCut >= ForgetCeilingSeconds)
            _ceiling = _max;
        if (settled && (loss > SevereLoss || queueMs > DeepQueueMs))
        {
            Cut(now, rate, queueMs > QueueMs);
            rate *= 0.7;
        }
        else if (settled && (loss > HeavyLoss || queueMs > QueueMs))
        {
            Cut(now, rate, queueMs > QueueMs);
            rate *= 0.85;
        }
        else if (loss < HeavyLoss / 2 && queueMs < QuietQueueMs && now - _lastCut >= HoldAfterCutSeconds)
        {
            if (rate < _ceiling * NearCeiling)
            {
                rate += System.Math.Max(50_000, rate * (rate < _ceiling * FarUnderCeiling ? 0.1 : 0.05));
            }
            else if (now - _lastNearStep >= NearStepSeconds)
            {
                _lastNearStep = now;
                double cap = now - _lastQueueCut < UnderCeilingSeconds ? _ceiling * UnderCeiling : double.MaxValue;
                rate = System.Math.Max(rate, System.Math.Min(rate + System.Math.Max(50_000, rate * NearStep), cap));
            }
            if (rate > _ceiling * PastCeiling)
                _ceiling = _max;
        }
        Current = (int)System.Math.Clamp(rate, _min, _max);
        return Current;
    }

    private void Cut(double now, double rate, bool queue)
    {
        if (queue)
        {
            if (now - _lastQueueCut > EpisodeSeconds)
                _ceiling = rate;
            _lastQueueCut = now;
        }
        _lastCut = now;
        Cuts++;
    }
}
