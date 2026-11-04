// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Godot;

namespace Lumora.Fluids.Hooks;

// marks only between compute lists, the only place the device accepts one
// godot's profiler shares the bloody pool so marks are found by name. NaN until a reading lands
// a reading counts only when begin and end return in one batch, a mid-frame flush splits pairs and reads as a stall -xlinka
public sealed class FluidGpuTimers
{
    private const int Ring = 4;

    private static int _nextId;

    private readonly string _prefix;
    private readonly string[] _begin = new string[Ring];
    private readonly string[] _end = new string[Ring];
    private int _ring;
    private readonly double[] _seenBegin = new double[Ring];
    private readonly double[] _seenEnd = new double[Ring];
    private double _lastBegin = -1;
    private double _lastLoneEnd = -1;

    public FluidGpuTimers(RenderingDevice device)
    {
        Device = device;
        _prefix = "fluid" + _nextId++ + "|";
        for (int i = 0; i < Ring; i++)
        {
            _begin[i] = _prefix + i + "|begin";
            _end[i] = _prefix + i + "|end";
        }
    }

    public RenderingDevice Device { get; }

    // NaN before the first reading
    public double LastGpuMs { get; private set; } = double.NaN;

    public long Readings { get; private set; }

    // ends that came back without their begin, a flush split the pair
    public long Splits { get; private set; }

    public void Begin()
    {
        _ring = (_ring + 1) % Ring;
        Device.CaptureTimestamp(_begin[_ring]);
    }

    public void End()
    {
        Device.CaptureTimestamp(_end[_ring]);
    }

    // reads our timestamps the device returned since the last call
    public void Collect()
    {
        uint count = Device.GetCapturedTimestampsCount();
        if (count == 0)
            return;
        Array.Fill(_seenBegin, -1);
        Array.Fill(_seenEnd, -1);
        for (uint i = 0; i < count; i++)
        {
            string name = Device.GetCapturedTimestampName(i);
            if (!name.StartsWith(_prefix, StringComparison.Ordinal) || name.Length <= _prefix.Length + 1)
                continue;
            int slot = name[_prefix.Length] - '0';
            if ((uint)slot >= Ring || name[_prefix.Length + 1] != '|')
                continue;
            double t = Device.GetCapturedTimestampGpuTime(i) / 1e6;
            if (name.EndsWith("|begin", StringComparison.Ordinal))
                _seenBegin[slot] = t;
            else if (name.EndsWith("|end", StringComparison.Ordinal))
                _seenEnd[slot] = t;
        }
        int best = -1;
        for (int r = 0; r < Ring; r++)
        {
            if (_seenEnd[r] < 0)
                continue;
            if (_seenBegin[r] < 0)
            {
                if (_seenEnd[r] != _lastLoneEnd)
                {
                    _lastLoneEnd = _seenEnd[r];
                    Splits++;
                }
                continue;
            }
            if (_seenEnd[r] >= _seenBegin[r] && (best < 0 || _seenBegin[r] > _seenBegin[best]))
                best = r;
        }
        // same batch can be read twice before its slot comes round again, it counts once
        if (best < 0 || _seenBegin[best] == _lastBegin)
            return;
        _lastBegin = _seenBegin[best];
        LastGpuMs = _seenEnd[best] - _seenBegin[best];
        Readings++;
    }
}
