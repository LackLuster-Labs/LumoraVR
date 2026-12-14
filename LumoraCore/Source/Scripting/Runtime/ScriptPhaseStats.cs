// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Core.Scripting;

public sealed class ScriptPhaseStats
{
    public double LastMs { get; private set; }
    public double LastScriptsMs { get; private set; }

    // managed bytes the scripts lap allocated on the world thread last frame, a lap that churns shows here first
    public long LastAllocatedBytes { get; private set; }

    public bool HasWindow { get; private set; }
    public double AverageMs { get; private set; }
    public double PeakMs { get; private set; }
    public double CallsPerSecond { get; private set; }
    public double FuelPerSecond { get; private set; }
    public int Frames { get; private set; }

    private double _windowStart = double.NaN;
    private double _windowMs;
    private double _windowPeak;
    private int _windowFrames;
    private long _windowCalls;
    private long _windowFuel;

    internal void Call(long fuel)
    {
        _windowCalls++;
        _windowFuel += fuel;
    }

    internal void EndFrame(double now, double totalMs, double scriptsMs, long allocated)
    {
        LastMs = totalMs;
        LastScriptsMs = scriptsMs;
        LastAllocatedBytes = allocated;
        if (double.IsNaN(_windowStart))
            _windowStart = now;
        _windowMs += totalMs;
        if (totalMs > _windowPeak)
            _windowPeak = totalMs;
        _windowFrames++;

        double elapsed = now - _windowStart;
        if (elapsed < ScriptRuntimeStats.WindowSeconds)
            return;
        AverageMs = _windowMs / _windowFrames;
        PeakMs = _windowPeak;
        CallsPerSecond = _windowCalls / elapsed;
        FuelPerSecond = _windowFuel / elapsed;
        Frames = _windowFrames;
        HasWindow = true;

        _windowStart = now;
        _windowMs = 0;
        _windowPeak = 0;
        _windowFrames = 0;
        _windowCalls = 0;
        _windowFuel = 0;
    }
}
