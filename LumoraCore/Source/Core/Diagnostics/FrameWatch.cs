// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Text;

namespace Lumora.Core;

// use wall time because engine delta is capped
// report world and view rates separately and include GC/page faults to distinguish outside-world stalls - xlinka
public static class FrameWatch
{
    private const double SlowBelowFps = 30.0;
    private const double WindowSeconds = 5.0;
    private const double RepeatSeconds = 60.0;

    // frame cap in force, 0 = none. a game held at 30 by its own cap isn't slow
    public static int FrameCap { get; set; }

    private readonly record struct Start(long Updates, double Ms);

    private static readonly Dictionary<World, Start> _atStart = new();
    private static long _windowStart;
    private static long _lastReport;
    private static int _frames;
    private static long _gcPauseTicksAtStart;
    private static int _gen2AtStart;
    private static long _faultsAtStart;
    private static long _viewFramesAtStart = -1;
    private static long _pipelinesAtStart;

    public static void Tick(Engine engine)
    {
        long now = Stopwatch.GetTimestamp();
        if (_windowStart == 0)
        {
            Restart(engine, now);
            return;
        }
        _frames++;
        double seconds = (now - _windowStart) / (double)Stopwatch.Frequency;
        if (seconds < WindowSeconds)
            return;

        double fps = _frames / seconds;
        bool capped = FrameCap > 0 && FrameCap <= SlowBelowFps;
        bool quiet = _lastReport != 0 && (now - _lastReport) / (double)Stopwatch.Frequency < RepeatSeconds;
        if (fps < SlowBelowFps && !capped && !quiet && !Engine.IsDedicatedServer)
        {
            _lastReport = now;
            Report(engine, fps, seconds);
        }
        Restart(engine, now);
    }

    private static void Restart(Engine engine, long now)
    {
        _windowStart = now;
        _frames = 0;
        _atStart.Clear();
        _gcPauseTicksAtStart = GC.GetTotalPauseDuration().Ticks;
        _gen2AtStart = GC.CollectionCount(2);
        _faultsAtStart = OwnProcessMemory.TryRead(out _, out _, out long faults) ? faults : -1;
        _viewFramesAtStart = FrameDecoupler.Current?.ViewFrames ?? -1;
        _pipelinesAtStart = MemoryWatch.PipelinesCompiled;
        var worlds = engine.WorldManager?.Worlds;
        if (worlds == null)
            return;
        for (int i = 0; i < worlds.Count; i++)
            _atStart[worlds[i]] = new Start(worlds[i].Metrics.UpdatesProcessed, worlds[i].Metrics.TotalUpdateMs);
    }

    private static void Report(Engine engine, double fps, double seconds)
    {
        var parts = new StringBuilder();
        double spentMs = 0.0;
        var worlds = engine.WorldManager?.Worlds;
        for (int i = 0; worlds != null && i < worlds.Count; i++)
        {
            var world = worlds[i];
            _atStart.TryGetValue(world, out var before);
            long ticks = world.Metrics.UpdatesProcessed - before.Updates;
            if (ticks <= 0)
                continue;
            double ms = world.Metrics.TotalUpdateMs - before.Ms;
            spentMs += ms;
            if (parts.Length > 0)
                parts.Append(", ");
            parts.Append($"'{world.Name}' ({world.Focus}) {ms / ticks:0.0} ms x {ticks / seconds:0.#}/s");
        }
        double gcMs = (GC.GetTotalPauseDuration().Ticks - _gcPauseTicksAtStart) / (double)TimeSpan.TicksPerMillisecond;
        int gen2 = GC.CollectionCount(2) - _gen2AtStart;
        string faulted = OwnProcessMemory.TryRead(out _, out _, out long faults) && _faultsAtStart >= 0 ? $", {faults - _faultsAtStart:N0} page faults" : "";
        int load = OwnProcessMemory.MachineLoad();
        string machine = load >= 0 ? $", machine memory {load}% in use" : "";
        // a first visit compiles the worlds pipelines and the view waits on them
        long pipelines = MemoryWatch.PipelinesCompiled - _pipelinesAtStart;
        string compiled = pipelines > 0 ? $", {pipelines} pipelines compiled" : "";
        Logging.Logger.Log($"FrameWatch: {fps:0} fps over {seconds:0} s, {1000.0 / fps:0} ms a frame, {spentMs / _frames:0} ms of it in world updates: "
            + $"{parts}; {View(seconds)}{Assets.Asset.LoadingCount} assets loading, {Engine.PlatformWorkPending} uploads queued; "
            + $"collector paused {gcMs:0} ms ({gen2} full){faulted}{machine}{compiled}");
    }

    // empty without a view that tells us its frames, a server or a test
    private static string View(double seconds)
    {
        var decoupler = FrameDecoupler.Current;
        if (decoupler == null || _viewFramesAtStart < 0 || seconds <= 0.0)
            return "";
        double viewFps = (decoupler.ViewFrames - _viewFramesAtStart) / seconds;
        string own = decoupler.OwnFrameMs >= 0.0 ? $", {decoupler.OwnFrameMs:0.0} ms a frame outside the world" : "";
        string beside = decoupler.ViewFirst
            ? $", view first with {decoupler.ViewBusyMs:0.0} ms its own, world gets {decoupler.SliceMs:0.0} ms of each frame"
            : decoupler.Decoupled
                ? $", world beside it in {decoupler.SliceMs:0.0} ms slices of a {decoupler.HeldPeriodMs:0.0} ms frame"
                : "";
        return $"view {viewFps:0} fps{own}{beside}; ";
    }
}
