// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Diagnostics;
using System.Text;
using Godot;
using Lumora.Core.Logging;
using LumoraLogger = Lumora.Core.Logging.Logger;

namespace Lumora.Source.Godot.Bootstrap;

// what the render thread is stuck on, from the render-waits engine patch. without it a freeze just shows the main
// thread waiting for the render thread and fuck all about why. the watchdog asks while a frame is stuck, finished
// waits of a quarter second and more land in the log by themselves - xlinka
internal static class RenderWaits
{
    private const double EverySeconds = 1.0;
    // after this many reports only one every QuietSeconds, or a machine thats always slow floods the log
    private const int ChattyReports = 20;
    private const double QuietSeconds = 30.0;

    private static readonly StringName CurrentWait = "get_render_wait";
    private static readonly StringName TakeWaits = "take_render_waits";

    private static bool _supported;
    private static long _polled;
    private static int _reports;

    public static void Start()
    {
        _supported = RenderingServer.Singleton.HasMethod(CurrentWait) && RenderingServer.Singleton.HasMethod(TakeWaits);
        if (_supported)
            MainThreadWatch.RenderThreadWait = Describe;
        else
            LumoraLogger.Log("Render thread: this engine build can't say what it waits on");
    }

    // any thread, the watchdog's. reads only, nothing here goes through the render queue
    private static string? Describe()
    {
        var wait = RenderingServer.Singleton.Call(CurrentWait).AsGodotArray();
        if (wait.Count < 3)
            return null;
        string what = wait[0].AsString();
        string builds = $"window pictures built {wait[2].AsInt64()} times so far";
        return what.Length == 0 ? $"waiting on nothing, {builds}" : $"{wait[1].AsInt64()} ms on {what}, {builds}";
    }

    // main thread, once a frame
    public static void Poll()
    {
        if (!_supported)
            return;
        long now = Stopwatch.GetTimestamp();
        if ((now - _polled) / (double)Stopwatch.Frequency < (_reports < ChattyReports ? EverySeconds : QuietSeconds))
            return;
        _polled = now;
        var waits = RenderingServer.Singleton.Call(TakeWaits).AsGodotArray();
        if (waits.Count == 0)
            return;
        _reports++;
        var line = new StringBuilder("Render thread: slow waits: ");
        for (int i = 0; i < waits.Count; i++)
        {
            var wait = waits[i].AsGodotArray();
            if (i > 0)
                line.Append(", ");
            line.Append($"{wait[1].AsInt64()} ms on {wait[0].AsString()}");
        }
        line.Append($"; {Describe()}");
        LumoraLogger.Log(line.ToString());
    }
}
