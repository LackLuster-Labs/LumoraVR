// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;

namespace Lumora.Audio;

// quarter-frame periods because whole lags split a 37.5 frame peak across 37 and 38 and it loses to its double at 75,
// annoying as hell
// tempos above about 170 BPM read as half of themselves
public sealed class TempoEstimator
{
    private const double CenterBpm = 120.0;
    private const double SpreadOctaves = 1.0;
    private const double MinHistorySeconds = 3.0;
    private const double Step = 0.25;

    private readonly float[] _history;
    private readonly double[] _envelope;
    private readonly double[] _correlation;
    private readonly int _minLag;
    private readonly int _maxLag;
    private readonly int _updateFrames;
    private readonly int _minFrames;
    private int _write;
    private long _pushed;
    private int _sinceUpdate;

    public TempoEstimator(float frameRate, float minBpm = 50f, float maxBpm = 220f, float historySeconds = 8f, float updateSeconds = 0.25f)
    {
        if (!(frameRate > 0f))
            throw new ArgumentOutOfRangeException(nameof(frameRate));
        FrameRate = frameRate;
        MinBpm = Math.Clamp(minBpm, 20f, 400f);
        MaxBpm = Math.Clamp(maxBpm, MinBpm + 1f, 600f);
        int length = Math.Max(16, (int)Math.Round(frameRate * Math.Clamp(historySeconds, 2f, 60f)));
        _history = new float[length];
        _envelope = new double[length];
        _minLag = Math.Max(1, (int)Math.Floor(60.0 * frameRate / MaxBpm));
        _maxLag = Math.Min(length / 3, (int)Math.Ceiling(60.0 * frameRate / MinBpm));
        _correlation = new double[2 * _maxLag + 3];
        _updateFrames = Math.Max(1, (int)Math.Round(frameRate * updateSeconds));
        _minFrames = Math.Min(length, (int)Math.Round(frameRate * MinHistorySeconds));
    }

    public float FrameRate { get; }

    public float MinBpm { get; }

    public float MaxBpm { get; }

    public float Bpm { get; private set; }

    public float Confidence { get; private set; }

    public void Reset()
    {
        Array.Clear(_history);
        _write = 0;
        _pushed = 0;
        _sinceUpdate = 0;
        Bpm = 0f;
        Confidence = 0f;
    }

    public void Push(float strength)
    {
        _history[_write] = float.IsFinite(strength) ? strength : 0f;
        _write = (_write + 1) % _history.Length;
        _pushed++;
        if (++_sinceUpdate >= _updateFrames && _pushed >= _minFrames)
        {
            _sinceUpdate = 0;
            Estimate();
        }
    }

    private void Estimate()
    {
        int n = (int)Math.Min(_pushed, _history.Length);
        int start = (_write - n + _history.Length) % _history.Length;
        double mean = 0.0;
        for (int i = 0; i < n; i++)
            mean += _history[(start + i) % _history.Length];
        mean /= n;
        double previous = _history[start] - mean;
        for (int i = 0; i < n; i++)
        {
            double current = _history[(start + i) % _history.Length] - mean;
            double next = i + 1 < n ? _history[(start + i + 1) % _history.Length] - mean : current;
            _envelope[i] = 0.25 * previous + 0.5 * current + 0.25 * next;
            previous = current;
        }
        double energy = 0.0;
        for (int i = 0; i < n; i++)
            energy += _envelope[i] * _envelope[i];
        if (energy <= 1e-12)
        {
            Bpm = 0f;
            Confidence = 0f;
            return;
        }

        int top = Math.Min(_correlation.Length - 1, n - 1);
        for (int lag = 0; lag <= top; lag++)
        {
            double sum = 0.0;
            for (int i = lag; i < n; i++)
                sum += _envelope[i] * _envelope[i - lag];
            _correlation[lag] = sum;
        }

        double best = -1.0;
        double bestScore = double.NegativeInfinity;
        double longest = Math.Min(_maxLag, top - 1);
        for (double period = _minLag; period <= longest; period += Step)
        {
            double score = Score(period, top);
            if (score > bestScore)
            {
                bestScore = score;
                best = period;
            }
        }
        if (best < 0.0 || bestScore <= 0.0)
        {
            Confidence = 0f;
            return;
        }

        double refined = best;
        if (best - Step >= 1.0 && best + Step <= top)
        {
            double before = Score(best - Step, top);
            double after = Score(best + Step, top);
            double curve = before - 2.0 * bestScore + after;
            if (curve < 0.0)
                refined += Step * Math.Clamp(0.5 * (before - after) / curve, -0.5, 0.5);
        }
        Bpm = (float)(60.0 * FrameRate / refined);
        Confidence = (float)Math.Clamp(At(refined, top) / energy, 0.0, 1.0);
    }

    // correlation at a fractional lag, linear between the lags either side
    private double At(double lag, int top)
    {
        if (lag < 0.0 || lag > top)
            return 0.0;
        int whole = (int)lag;
        double part = lag - whole;
        return whole + 1 <= top ? _correlation[whole] + part * (_correlation[whole + 1] - _correlation[whole]) : _correlation[whole];
    }

    private double Score(double period, int top)
    {
        double value = At(period, top);
        if (2.0 * period <= top)
            value += 0.5 * At(2.0 * period, top);
        double octaves = Math.Log2(60.0 * FrameRate / period / CenterBpm) / SpreadOctaves;
        return value * Math.Exp(-0.5 * octaves * octaves);
    }
}
