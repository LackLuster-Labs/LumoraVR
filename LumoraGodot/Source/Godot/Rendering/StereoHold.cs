// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Diagnostics;
using Godot;
using LumoraLogger = Lumora.Core.Logging.Logger;

namespace Lumora.Source.Godot.Rendering;

// a flat start (see WorkerLanes) has no stereo variants, the eyes' first two-view frame asks for every loaded shader's
// at once and waited on each one in view: 4.1 s for 24 toon shaders, 1.8 s with them built up front. after a switch to
// the headset the eyes draw the sky only while the variants build beside the frame, 1.3 to 2.6 s for 24 to 32, and
// the world comes in once the renderer has gone quiet, capped. its first frame then costs what it did before, the
// pipelines drawn at once. only the server's copy of the eye camera's mask is held, the node keeps its own and gives
// it back. once a run, never at a headset start, never where the variants were built up front.
// LUMORA_STEREO_HOLD=0 draws the world at once - xlinka
public static class StereoHold
{
    private const string OnDemandKey = "rendering/rendering_device/shaders/multiview_on_demand";
    // the walk asks for a few surfaces a frame, quiet this long means the variants it waits on are built
    private const double QuietSeconds = 1.0;
    private const double MinSeconds = 0.5;
    private const double CapSeconds = 15.0;

    private static bool _used;
    private static bool _listening;
    private static Camera3D? _camera;
    private static long _since;
    private static long _quietSince;
    private static long _lastCount;

    private static bool FlatStart => ProjectSettings.GetSetting(OnDemandKey, false).AsBool();

    // main thread, right before the eyes start drawing
    public static void Begin(Camera3D? camera)
    {
        if (_used || camera == null || !GodotObject.IsInstanceValid(camera))
            return;
        _used = true;
        if (System.Environment.GetEnvironmentVariable("LUMORA_STEREO_HOLD") == "0" || !FlatStart
            || global::Godot.Engine.GetMainLoop() is not SceneTree tree)
            return;
        _camera = camera;
        RenderingServer.CameraSetCullMask(camera.GetCameraRid(), 0);
        _since = _quietSince = Stopwatch.GetTimestamp();
        _lastCount = Builds();
        tree.ProcessFrame += Tick;
        if (!_listening)
        {
            _listening = true;
            Lumora.Source.Godot.Bootstrap.XRModeManager.ModeChanged += vr =>
            {
                if (!vr)
                    End("back on the desktop");
            };
        }
        LumoraLogger.Log("Stereo hold: this start built no stereo variants, the eyes draw the sky only while they build");
    }

    private static void Tick()
    {
        var camera = _camera;
        if (camera == null)
            return;
        if (!GodotObject.IsInstanceValid(camera))
        {
            End("the eye camera went");
            return;
        }
        long now = Stopwatch.GetTimestamp();
        long count = Builds();
        if (count != _lastCount)
        {
            _lastCount = count;
            _quietSince = now;
        }
        double held = Seconds(_since, now);
        if (Seconds(_quietSince, now) >= QuietSeconds && held >= MinSeconds)
            End($"built in {held:0.0} s");
        else if (held >= CapSeconds)
            End($"waited the cap, {held:0.0} s");
    }

    private static void End(string why)
    {
        var camera = _camera;
        if (camera == null)
            return;
        _camera = null;
        if (global::Godot.Engine.GetMainLoop() is SceneTree tree)
            tree.ProcessFrame -= Tick;
        if (GodotObject.IsInstanceValid(camera))
            RenderingServer.CameraSetCullMask(camera.GetCameraRid(), camera.CullMask);
        LumoraLogger.Log($"Stereo hold: the eyes draw the world again, {why}");
    }

    private static long Builds()
        => (long)RenderingServer.GetRenderingInfo(RenderingServer.RenderingInfo.PipelineCompilationsSurface)
            + (long)RenderingServer.GetRenderingInfo(RenderingServer.RenderingInfo.PipelineCompilationsMesh)
            + (long)RenderingServer.GetRenderingInfo(RenderingServer.RenderingInfo.PipelineCompilationsSpecialization)
            + (long)RenderingServer.GetRenderingInfo(RenderingServer.RenderingInfo.PipelineCompilationsDraw);

    private static double Seconds(long from, long to) => (to - from) / (double)Stopwatch.Frequency;
}
