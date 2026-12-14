// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core;
using Lumora.Script;

namespace Lumora.Core.Components;

[ComponentCategory("Utility")]
public class ValuePlotter : Component
{
    public readonly SyncRef<IField<float>> Source;
    [Quantity(typeof(TimeKind))]
    [OldName("UpdateInterval")]
    public readonly Sync<float> SampleInterval;
    [OldName("Points")]
    public readonly Sync<int> SampleCount;
    [OldName("MinRangeAdjustThreshold")]
    public readonly Sync<float> FloorMargin;
    [OldName("MinRangeAdjustMultiplier")]
    public readonly Sync<float> FloorFollow;
    [OldName("MaxRangeAdjustThreshold")]
    public readonly Sync<float> CeilingMargin;
    [OldName("MaxRangeAdjustMultiplier")]
    public readonly Sync<float> CeilingFollow;
    public readonly Sync<float> RangeMin;
    public readonly Sync<float> RangeMax;
    public readonly Sync<bool> AutoRange;

    private float[]? _buffer;
    private int _startIndex;
    private int _count;
    private double _lastUpdate;
    private int _version;

    public int Capacity => _buffer?.Length ?? 0;
    public int Count => _count;
    public int StartIndex => _startIndex;
    public int Version => _version;

    public ValuePlotter()
    {
        Source = new SyncRef<IField<float>>(this);
        SampleInterval = new Sync<float>(this, 0.05f);
        SampleCount = new Sync<int>(this, 128);
        FloorMargin = new Sync<float>(this, 1f);
        FloorFollow = new Sync<float>(this, 1f);
        CeilingMargin = new Sync<float>(this, 1f);
        CeilingFollow = new Sync<float>(this, 1f);
        RangeMin = new Sync<float>(this, 0f);
        RangeMax = new Sync<float>(this, 60f);
        AutoRange = new Sync<bool>(this, false);
    }

    public float GetSample(int index)
    {
        if (_buffer == null || _count == 0)
            return 0f;
        return _buffer[(_startIndex + index) % _buffer.Length];
    }

    public override void OnCommonUpdate()
    {
        base.OnCommonUpdate();
        var source = Source.Target;
        if (source == null || SampleCount.Value <= 0)
            return;

        EnsureBuffer();

        double now = Engine.Current?.Metrics?.TotalTime ?? 0;
        if (now - _lastUpdate < SampleInterval.Value)
            return;
        _lastUpdate = now;

        float value = source.Value;
        Push(value);
        if (AutoRange.Value)
            FitRange();
        else
            AdjustRange(value);
        _version++;
    }

    private void FitRange()
    {
        if (_buffer == null || _count == 0)
            return;

        float lo = float.MaxValue;
        float hi = float.MinValue;
        for (int i = 0; i < _count; i++)
        {
            float v = _buffer[(_startIndex + i) % _buffer.Length];
            if (v < lo) lo = v;
            if (v > hi) hi = v;
        }

        // pad 0.6 of the span each side, data fills the middle ~45% so the line stays clear of a rounded container's corners
        float pad = (hi - lo) * 0.6f;
        if (pad < 1f) pad = 1f;
        RangeMin.Value = lo - pad;
        RangeMax.Value = hi + pad;
    }

    private void EnsureBuffer()
    {
        int p = SampleCount.Value < 2 ? 2 : SampleCount.Value;
        if (_buffer == null || _buffer.Length != p)
        {
            _buffer = new float[p];
            _startIndex = 0;
            _count = 0;
        }
    }

    private void Push(float value)
    {
        if (_buffer == null) return;
        int len = _buffer.Length;
        if (_count < len)
        {
            _buffer[(_startIndex + _count) % len] = value;
            _count++;
        }
        else
        {
            _buffer[_startIndex] = value;
            _startIndex = (_startIndex + 1) % len;
        }
    }

    private void AdjustRange(float value)
    {
        float min = RangeMin.Value;
        float max = RangeMax.Value;
        float range = max - min;
        if (range <= 0f)
            return;

        float minThreshold = max - range * FloorMargin.Value;
        float maxThreshold = min + range * CeilingMargin.Value;
        if (value < minThreshold)
            RangeMin.Value -= (min - value) * FloorFollow.Value;
        else if (value > maxThreshold)
            RangeMax.Value += (value - max) * CeilingFollow.Value;
    }
}
