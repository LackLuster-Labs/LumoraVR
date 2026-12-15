// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Diagnostics;
using Godot;
using LumoraLogger = Lumora.Core.Logging.Logger;

namespace Lumora.Godot.Hooks;

// Time a no-op mesh query to isolate queued renderer work that would otherwise be charged to the next hook touching the renderer. - xlinka
public static class RendererQueueProbe
{
    private const double SlowMs = 50.0;

    private static Rid _mesh;

    public static void Shutdown()
    {
        if (_mesh.IsValid)
            RenderingServer.FreeRid(_mesh);
        _mesh = default;
    }

    // main thread only. with the renderer on its own thread that thread runs the queue and this query would only sit
    // out the frame being drawn, every world frame
    public static double Flush(string before)
    {
        using var frameStage = Lumora.Core.Logging.MainThreadWatch.Enter("renderer command queue flush");
        if (!RenderingServer.IsOnRenderThread())
            return 0.0;
        if (!_mesh.IsValid)
            _mesh = RenderingServer.MeshCreate();
        long started = Stopwatch.GetTimestamp();
        RenderingServer.MeshGetSurfaceCount(_mesh);
        double ms = Stopwatch.GetElapsedTime(started).TotalMilliseconds;
        if (ms >= SlowMs)
            LumoraLogger.Log($"RendererQueueProbe: {ms:F0} ms of renderer work other threads queued ran before {before}");
        return ms;
    }
}
