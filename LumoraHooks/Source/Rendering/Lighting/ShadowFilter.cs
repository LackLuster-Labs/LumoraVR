// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;
using Godot;
using LumoraLogger = Lumora.Core.Logging.Logger;

namespace Lumora.Godot.Helpers;

// filter changes invalidate material pipelines and wait for pending compiles - xlinka
// wait for low-priority lanes to empty, hold them while fallbacks rebuild, then release real pipeline builds - xlinka
// apply only the latest choice, unchanged choices cost nothing - xlinka
// the first Hard preset with point lights still rebuilds hemisphere pipelines, main thread only - xlinka
public static class ShadowFilter
{
    // a pick never waits longer than this for the pool, a long load can hold a lane that long
    private const double CapSeconds = 20.0;
    private const double RetrySeconds = 0.25;
    // how long the markers wait for each other before the lanes count as busy
    private const int MeetMs = 20;
    // frames the lanes stay held after the switch. a marker lets go by itself after HoldMs whatever happens, so a render
    // thread waiting on a held lane loses that long at worst. 30 frames measured no better than 4
    private const int HoldFrames = 4;
    private const int HoldMs = 3000;

    // the preset the renderer draws with, -1 before the first apply
    public static int Drawn { get; private set; } = -1;

    // raised on the main thread when Drawn changes
    public static event Action? Changed;

    private static int _wanted = -1;
    private static RenderingServer.ShadowQuality _wantedFilter;
    private static RenderingServer.ShadowQuality? _filter;
    private static long _askedAt;
    private static long _retryAt;
    private static int _probes;
    private static int _holdLeft;
    private static bool _appliedHeld;

    // DRAIN CHECK
    // the pool runs low priority tasks in arrival order a few lanes at a time and pipeline builds are low priority.
    // one marker per lane, when every marker runs at once nothing queued before them is still running and nothing
    // queued after them starts while they stay
    private static readonly int Lanes = LowPriorityLanes();
    private static readonly List<long> Markers = new();
    private static int _inside;
    private static int _finished;
    private static int _allIn;
    private static int _release;

    // first pick applies at once, nothing has pipelines to drop yet
    public static void Want(int preset, RenderingServer.ShadowQuality filter)
    {
        if (_wanted != preset)
            _askedAt = Stopwatch.GetTimestamp();
        _wanted = preset;
        _wantedFilter = filter;
        if (Drawn < 0)
            Apply("at start");
    }

    public static void Tick()
    {
        if (Markers.Count > 0)
        {
            TickMarkers();
            return;
        }
        if (_wanted < 0 || _wanted == Drawn)
            return;
        // same filter, every preset is Hard on standalone, so nothing for the renderer to rebuild
        if (_filter == _wantedFilter)
        {
            Apply("same filter");
            return;
        }
        if (Stopwatch.GetTimestamp() < _retryAt)
            return;
        Probe();
    }

    private static void TickMarkers()
    {
        bool allIn = Volatile.Read(ref _allIn) == 1;
        if (allIn && !_appliedHeld)
        {
            _appliedHeld = true;
            if (_wanted >= 0 && _wanted != Drawn)
            {
                Apply("pool quiet");
                _holdLeft = HoldFrames;
            }
            else
            {
                Volatile.Write(ref _release, 1);
            }
        }
        if (_holdLeft > 0 && --_holdLeft == 0)
            Volatile.Write(ref _release, 1);

        if (Volatile.Read(ref _finished) < Markers.Count)
            return;
        foreach (long id in Markers)
            WorkerThreadPool.WaitForTaskCompletion(id);
        Markers.Clear();
        _holdLeft = 0;
        if (_appliedHeld || _wanted < 0 || _wanted == Drawn)
            return;
        if (Seconds(_askedAt) >= CapSeconds)
            Apply("pool still busy, waited the cap");
        else
            _retryAt = Stopwatch.GetTimestamp() + (long)(RetrySeconds * Stopwatch.Frequency);
    }

    private static void Probe()
    {
        _probes++;
        _appliedHeld = false;
        Volatile.Write(ref _inside, 0);
        Volatile.Write(ref _finished, 0);
        Volatile.Write(ref _allIn, 0);
        Volatile.Write(ref _release, 0);
        var marker = Callable.From((Action)Marker);
        for (int i = 0; i < Lanes; i++)
            Markers.Add(WorkerThreadPool.AddTask(marker, false, "Shadow filter lane hold"));
    }

    private static void Marker()
    {
        if (Interlocked.Increment(ref _inside) >= Lanes)
            Volatile.Write(ref _allIn, 1);
        var held = Stopwatch.StartNew();
        while (Volatile.Read(ref _allIn) == 0 && held.ElapsedMilliseconds < MeetMs)
            Thread.Sleep(1);
        if (Volatile.Read(ref _allIn) == 1)
        {
            while (Volatile.Read(ref _release) == 0 && held.ElapsedMilliseconds < HoldMs)
                Thread.Sleep(1);
        }
        Interlocked.Decrement(ref _inside);
        Interlocked.Increment(ref _finished);
    }

    private static void Apply(string why)
    {
        double waited = Seconds(_askedAt);
        if (_filter != _wantedFilter)
        {
            RenderingServer.PositionalSoftShadowFilterSetQuality(_wantedFilter);
            RenderingServer.DirectionalSoftShadowFilterSetQuality(_wantedFilter);
            _filter = _wantedFilter;
        }
        Drawn = _wanted;
        LumoraLogger.Log($"Shadows: soft shadow filter {_wantedFilter} drawn ({why}, {waited:0.00} s after the pick, {_probes} pool checks)");
        _probes = 0;
        Changed?.Invoke();
    }

    private static double Seconds(long since) => (Stopwatch.GetTimestamp() - since) / (double)Stopwatch.Frequency;

    // the pools own share, max_threads or every core times the low priority ratio, at least one lane
    private static int LowPriorityLanes()
    {
        int threads = ProjectSettings.GetSetting("threading/worker_pool/max_threads", -1).AsInt32();
        if (threads <= 0)
            threads = OS.GetProcessorCount();
        double ratio = ProjectSettings.GetSetting("threading/worker_pool/low_priority_thread_ratio", 0.3).AsDouble();
        return System.Math.Clamp((int)(threads * ratio), 1, System.Math.Max(1, threads - 1));
    }
}
