// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Godot;
using GodotEngine = Godot.Engine;

namespace Lumora.Fluids.Hooks;

// a mid-frame device flush, sync read or full staging buffer or swapchain resize, resolves and overwrites the marks
// early, brilliant
// a reading counts only when both marks return in one batch. no fresh reading = NaN, never a plausible number -xlinka
public sealed class FluidChainTimer
{
    private const int Ring = 8;

    private static int _nextId;

    private readonly string _prefix;
    private readonly string[] _begin = new string[Ring];
    private readonly string[] _end = new string[Ring];
    private readonly double[] _seenBegin = new double[Ring];
    private readonly double[] _seenEnd = new double[Ring];
    private int _ring;
    private double _lastBegin = -1;
    private double _lastLoneEnd = -1;

    public FluidChainTimer(RenderingDevice device)
    {
        Device = device;
        _prefix = "fluidchain" + _nextId++ + "|";
        for (int i = 0; i < Ring; i++)
        {
            _begin[i] = _prefix + i + "|b";
            _end[i] = _prefix + i + "|e";
        }
    }

    public RenderingDevice Device { get; }

    // NaN before the first reading
    public double LastGpuMs { get; private set; } = double.NaN;

    public long Readings { get; private set; }

    // ends that came back without their begin, a flush split the pair
    public long Splits { get; private set; }

    // engine frames-drawn count when the last reading landed
    public ulong LastReadingFrame { get; private set; }

    // last reading if at most maxFrames drawn frames old, else NaN
    public double FreshMs(int maxFrames)
        => Readings > 0 && (ulong)GodotEngine.GetFramesDrawn() - LastReadingFrame <= (ulong)maxFrames ? LastGpuMs : double.NaN;

    public void Begin()
    {
        _ring = (_ring + 1) % Ring;
        Device.CaptureTimestamp(_begin[_ring]);
    }

    public void End() => Device.CaptureTimestamp(_end[_ring]);

    // reads this slot's batch, call each frame before the next Begin
    public void Collect()
    {
        uint count = Device.GetCapturedTimestampsCount();
        if (count == 0)
            return;
        Array.Fill(_seenBegin, -1);
        Array.Fill(_seenEnd, -1);
        bool any = false;
        int at = _prefix.Length;
        for (uint i = 0; i < count; i++)
        {
            string name = Device.GetCapturedTimestampName(i);
            if (name.Length != at + 3 || !name.StartsWith(_prefix, StringComparison.Ordinal))
                continue;
            int slot = name[at] - '0';
            if ((uint)slot >= Ring)
                continue;
            double t = Device.GetCapturedTimestampGpuTime(i) / 1e6;
            if (name[at + 2] == 'b')
                _seenBegin[slot] = t;
            else
                _seenEnd[slot] = t;
            any = true;
        }
        if (!any)
            return;
        double begin = -1, end = -1;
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
            if (_seenBegin[r] > begin && _seenEnd[r] >= _seenBegin[r])
            {
                begin = _seenBegin[r];
                end = _seenEnd[r];
            }
        }
        // same batch can be read twice before its slot comes round again, count it once
        if (begin < 0 || begin == _lastBegin)
            return;
        _lastBegin = begin;
        LastGpuMs = end - begin;
        Readings++;
        LastReadingFrame = (ulong)GodotEngine.GetFramesDrawn();
    }
}
