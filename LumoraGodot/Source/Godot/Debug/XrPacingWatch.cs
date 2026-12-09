// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;

namespace Lumora.Godot.Debug;

internal sealed class XrPacingWatch
{
    private const double WindowMs = 5000.0;
    private const long RepeatMs = 60000;
    private const double SlowPeriods = 1.5;

    internal readonly record struct Sample(double FrameMs, double FrameGapMs, double RuntimePeriodMs, double DisplayStepMs);

    private bool _active;
    private long _frame;
    private int _frames;
    private double _wallMs;
    private double _referenceMs;
    private double _gapMs;
    private int _gaps;
    private double _runtimeMs;
    private int _runtimeSamples;
    private long _displayTime;
    private long _displayFrame;
    private double _displayAdvanceMs;
    private long _displayFrames;
    private bool _reported;
    private long _lastReport;

    public void Reset()
    {
        _active = false;
        _frame = 0;
        ClearWindow();
    }

    private void ClearWindow()
    {
        _frames = 0;
        _wallMs = 0.0;
        _referenceMs = 0.0;
        _gapMs = 0.0;
        _gaps = 0;
        _runtimeMs = 0.0;
        _runtimeSamples = 0;
        _displayTime = 0;
        _displayFrame = 0;
        _displayAdvanceMs = 0.0;
        _displayFrames = 0;
    }

    public void Frame(bool active, double wallMs, double frameGapMs, double referencePeriodMs)
    {
        if (!active || !double.IsFinite(wallMs) || wallMs <= 0.0
            || !double.IsFinite(referencePeriodMs) || referencePeriodMs <= 0.0)
        {
            Reset();
            return;
        }
        _frame++;
        if (!_active)
        {
            _active = true;
            return;
        }

        _frames++;
        _wallMs += wallMs;
        _referenceMs += referencePeriodMs;
        if (double.IsFinite(frameGapMs) && frameGapMs >= 0.0 && frameGapMs <= wallMs)
        {
            _gapMs += frameGapMs;
            _gaps++;
        }
    }

    public void Runtime(long displayTimeNs, double periodMs)
    {
        if (!_active)
            return;
        if (displayTimeNs <= 0 || !double.IsFinite(periodMs) || periodMs <= 0.0 || periodMs >= 500.0
            || _displayTime != 0 && displayTimeNs <= _displayTime)
        {
            Reset();
            return;
        }

        if (_displayTime != 0 && _frame > _displayFrame)
        {
            // timing is sampled every few frames so divide by the frames between reads - xlinka
            _displayAdvanceMs += (displayTimeNs - _displayTime) / 1_000_000.0;
            _displayFrames += _frame - _displayFrame;
        }
        _displayTime = displayTimeNs;
        _displayFrame = _frame;
        _runtimeMs += periodMs;
        _runtimeSamples++;
    }

    public bool TryReport(long nowMs, out Sample sample)
    {
        sample = default;
        if (_wallMs < WindowMs || _frames == 0 || _runtimeSamples == 0 || _displayFrames == 0)
            return false;

        bool slow = _wallMs > _referenceMs * SlowPeriods;
        var measured = new Sample(_wallMs / _frames, _gaps > 0 ? _gapMs / _gaps : -1.0,
            _runtimeMs / _runtimeSamples, _displayAdvanceMs / _displayFrames);
        ClearWindow();
        if (!slow || _reported && nowMs - _lastReport < RepeatMs)
            return false;

        _reported = true;
        _lastReport = nowMs;
        sample = measured;
        return true;
    }
}
