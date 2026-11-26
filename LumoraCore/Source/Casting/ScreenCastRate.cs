// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Core.Casting;

// reduce bitrate for queue growth and loss beyond parity coverage then recover slowly
// use the worst viewer and remember the last congested rate to avoid refilling the same queue - xlinka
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
    // near the ceiling a step only every couple of seconds, and for a while after a cut it stays a little under it.
    // probing back up every few seconds overflowed a full upload several times a minute
    private const double NearStepSeconds = 2.0;
    private const double UnderCeilingSeconds = 20.0;
    private const double UnderCeiling = 0.95;

    private readonly int _min;
    private readonly int _max;
    private double _lastCut = double.NegativeInfinity;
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

    // loss 0..1 of the newest half second, queue in ms, frames a viewer could not rebuild since the last call
    public int Evaluate(double now, double loss, double queueMs, int lostFrames)
    {
        double rate = Current;
        bool settled = now - _lastCut >= SettleSeconds;
        if (settled && (loss > SevereLoss || queueMs > DeepQueueMs))
        {
            Cut(now, rate);
            rate *= 0.7;
        }
        else if (settled && (loss > HeavyLoss || queueMs > QueueMs))
        {
            Cut(now, rate);
            rate *= 0.85;
        }
        else if (loss < HeavyLoss / 2 && queueMs < QuietQueueMs && lostFrames == 0 && now - _lastCut >= HoldAfterCutSeconds)
        {
            if (rate < _ceiling * NearCeiling)
            {
                rate += System.Math.Max(50_000, rate * (rate < _ceiling * FarUnderCeiling ? 0.1 : 0.05));
            }
            else if (now - _lastNearStep >= NearStepSeconds)
            {
                _lastNearStep = now;
                double cap = now - _lastCut < UnderCeilingSeconds ? _ceiling * UnderCeiling : double.MaxValue;
                rate = System.Math.Max(rate, System.Math.Min(rate + System.Math.Max(50_000, rate * 0.015), cap));
            }
            // past the old ceiling without a queue, the link got better
            if (rate > _ceiling)
                _ceiling = rate;
        }
        Current = (int)System.Math.Clamp(rate, _min, _max);
        return Current;
    }

    private void Cut(double now, double rate)
    {
        if (now - _lastCut > EpisodeSeconds)
            _ceiling = rate;
        _lastCut = now;
        Cuts++;
    }
}
