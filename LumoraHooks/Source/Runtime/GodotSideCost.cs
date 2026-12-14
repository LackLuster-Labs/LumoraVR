// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Diagnostics;

namespace Lumora.Godot.Hooks;

// Attribute Godot callbacks to Lumora while the debug console is open. The runner's _Process defines frame boundaries; stage timing excludes nested Lumora scopes. - xlinka
public static class GodotSideCost
{
    public static volatile bool Enabled;

    public enum Stage
    {
        After,
        Draw,
        Between,
        Physics,
        Before,
    }

    public const int StageCount = 5;

    private static readonly object _lock = new();
    private static Dictionary<string, (double Ms, int Calls)> _current = new(StringComparer.Ordinal);
    private static Dictionary<string, (double Ms, int Calls)> _last = new(StringComparer.Ordinal);
    private static readonly double[] _oursIn = new double[StageCount];
    private static readonly double[] _lastOursIn = new double[StageCount];
    private static Stage _stage = Stage.After;
    private static readonly double MsPerTick = 1000.0 / Stopwatch.Frequency;

    public readonly struct Scope : IDisposable
    {
        private readonly string? _name;
        private readonly long _start;
        private readonly long _pauseStart;

        internal Scope(string name, long start, long pauseStart)
        {
            _name = name;
            _start = start;
            _pauseStart = pauseStart;
        }

        // a stop inside the scope goes on the stage's GC pause row, counted there once
        public void Dispose()
        {
            if (_name == null)
                return;
            double ms = (Stopwatch.GetTimestamp() - _start) * MsPerTick;
            double paused = (GC.GetTotalPauseDuration().Ticks - _pauseStart) / (double)TimeSpan.TicksPerMillisecond;
            Add(_name, System.Math.Max(0.0, ms - System.Math.Max(0.0, paused)));
        }
    }

    public static Scope Time(string name)
        => Enabled ? new Scope(name, Stopwatch.GetTimestamp(), GC.GetTotalPauseDuration().Ticks) : default;

    // a collector stop main waited out inside a stage, on its own row and out of the stage like our own code
    public static void AddCollectorPause(double ms)
    {
        if (Enabled && ms > 0.0)
            Add("GC pause", ms);
    }

    public static void EnterStage(Stage stage)
    {
        lock (_lock)
            _stage = stage;
    }

    private static void Add(string name, double ms)
    {
        lock (_lock)
        {
            _current[name] = _current.TryGetValue(name, out var seen) ? (seen.Ms + ms, seen.Calls + 1) : (ms, 1);
            _oursIn[(int)_stage] += ms;
        }
    }

    // the runner calls this as its frame starts, what came before is one whole frame
    public static void EndFrame()
    {
        lock (_lock)
        {
            (_last, _current) = (_current, _last);
            _current.Clear();
            Array.Copy(_oursIn, _lastOursIn, StageCount);
            Array.Clear(_oursIn);
        }
    }

    public static double LastOursIn(Stage stage)
    {
        lock (_lock)
            return _lastOursIn[(int)stage];
    }

    public static void CollectLast(List<(string Name, double Ms, int Calls)> into)
    {
        into.Clear();
        lock (_lock)
        {
            foreach (var pair in _last)
                into.Add((pair.Key, pair.Value.Ms, pair.Value.Calls));
        }
    }
}
