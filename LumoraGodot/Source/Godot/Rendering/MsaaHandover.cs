// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Collections.Generic;
using System.Diagnostics;
using Godot;
using LumoraLogger = Lumora.Core.Logging.Logger;

namespace Lumora.Source.Godot.Rendering;

// the renderer builds every surface's pipelines in the background before its first draw, for the sample count project
// settings name. that stayed at none while the window drew at 2x, so the background builds went unused and every
// surface's real pipelines were built at draw time on the frame. the setting follows the viewport that draws the world.
// a sample count change rebuilds every pipeline, so that viewport keeps drawing at its old count while the new ones
// build in the background and takes the new count once the renderer has gone quiet - xlinka
public static class MsaaHandover
{
    private const string TargetKey = "rendering/anti_aliasing/quality/msaa_3d";
    // the background walk asks for a few surfaces a frame, quiet this long means it reached the end
    private const double QuietSeconds = 1.0;
    // then the builds it queued get about this long each on the compile threads, capped
    private const double SecondsPerBuild = 0.025;
    private const double BuildWaitCap = 30.0;
    // never longer than this whatever the renderer is doing
    private const double CapSeconds = 45.0;

    private static readonly HashSet<ulong> Seen = new();
    private static Viewport? _viewport;
    private static Viewport.Msaa _wanted;
    private static long _askedAt;
    private static long _quietSince;
    private static long _queuedFrom;
    private static long _lastCount;

    // main thread. the first count a viewport gets lands at once, it has nothing drawn to rebuild
    public static void Set(Viewport viewport, Viewport.Msaa msaa)
    {
        if (viewport == null)
            return;
        Target(msaa);
        if (viewport.Msaa3D == msaa)
        {
            if (ReferenceEquals(_viewport, viewport))
                _viewport = null;
            Seen.Add(viewport.GetInstanceId());
            return;
        }
        if (Seen.Add(viewport.GetInstanceId()))
        {
            viewport.Msaa3D = msaa;
            return;
        }
        if (ReferenceEquals(_viewport, viewport) && _wanted == msaa)
            return;
        if (_viewport != null && GodotObject.IsInstanceValid(_viewport) && !ReferenceEquals(_viewport, viewport))
            Land("another viewport took over");
        _viewport = viewport;
        _wanted = msaa;
        _askedAt = _quietSince = Stopwatch.GetTimestamp();
        _queuedFrom = _lastCount = BackgroundBuilds();
    }

    public static void Tick()
    {
        var viewport = _viewport;
        if (viewport == null)
            return;
        if (!GodotObject.IsInstanceValid(viewport))
        {
            _viewport = null;
            return;
        }
        long now = Stopwatch.GetTimestamp();
        long count = BackgroundBuilds();
        if (count != _lastCount)
        {
            _lastCount = count;
            _quietSince = now;
        }
        double waited = Seconds(_askedAt, now);
        double quiet = Seconds(_quietSince, now);
        double builds = System.Math.Min(BuildWaitCap, (count - _queuedFrom) * SecondsPerBuild / CompileThreads());
        if (quiet >= QuietSeconds + builds)
            Land($"{count - _queuedFrom} pipelines built ahead in {waited:0.0} s");
        else if (waited >= CapSeconds)
            Land($"waited the cap, {count - _queuedFrom} pipelines asked for so far");
    }

    private static void Land(string why)
    {
        var viewport = _viewport!;
        _viewport = null;
        viewport.Msaa3D = _wanted;
        LumoraLogger.Log($"Anti-aliasing: {_wanted} drawn ({why})");
    }

    private static void Target(Viewport.Msaa msaa)
    {
        int value = (int)msaa;
        if (ProjectSettings.GetSetting(TargetKey, 0).AsInt32() == value)
            return;
        ProjectSettings.SetSetting(TargetKey, value);
        LumoraLogger.Log($"Anti-aliasing: surface pipelines are built ahead for {msaa}");
    }

    private static long BackgroundBuilds()
        => (long)RenderingServer.GetRenderingInfo(RenderingServer.RenderingInfo.PipelineCompilationsSurface)
            + (long)RenderingServer.GetRenderingInfo(RenderingServer.RenderingInfo.PipelineCompilationsMesh);

    // pipelines build on half the engine's workers, at least two, or on the engine's pipeline lane where it has one
    private static int CompileThreads()
    {
        if (Lumora.Source.Godot.Bootstrap.WorkerLanes.EngineLanes)
        {
            int lanes = ProjectSettings.GetSetting("rendering/rendering_device/shaders/compile_lane_threads", 0).AsInt32();
            if (lanes <= 0)
                lanes = System.Math.Max(2, OS.GetProcessorCount() / 2);
            return System.Math.Max(2, lanes - System.Math.Max(1, lanes / 2));
        }
        int threads = ProjectSettings.GetSetting("threading/worker_pool/max_threads", -1).AsInt32();
        if (threads <= 0)
            threads = OS.GetProcessorCount();
        return System.Math.Max(2, threads / 2);
    }

    private static double Seconds(long from, long to) => (to - from) / (double)Stopwatch.Frequency;
}
