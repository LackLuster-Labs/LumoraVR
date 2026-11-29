// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Godot;
using LumoraLogger = Lumora.Core.Logging.Logger;

namespace Lumora.Godot.Debug;

// drain queued render work here so its stalls arent attributed to the next unrelated renderer call - xlinka
internal static class RenderQueueWatch
{
    private const double SlowMs = 25.0;
    private const double AlwaysMs = 250.0;
    private const double RepeatSeconds = 30.0;

    private static Rid _probe;
    private static long _quietUntil;

    // with the renderer on its own thread that thread runs the queue, and this call would only wait out its frame
    public static void Tick()
    {
        if (!RenderingServer.IsOnRenderThread())
            return;
        if (!_probe.IsValid)
            _probe = RenderingServer.MeshCreate();
        long start = System.Diagnostics.Stopwatch.GetTimestamp();
        RenderingServer.MeshGetSurfaceCount(_probe);
        long end = System.Diagnostics.Stopwatch.GetTimestamp();
        double ms = (end - start) * 1000.0 / System.Diagnostics.Stopwatch.Frequency;
        if (ms < SlowMs || (ms < AlwaysMs && end < _quietUntil))
            return;
        _quietUntil = end + (long)(RepeatSeconds * System.Diagnostics.Stopwatch.Frequency);
        LumoraLogger.Log($"Render queue: {ms:F0} ms on the main thread running what other threads queued (frees, mostly)");
    }

    public static void Shutdown()
    {
        if (_probe.IsValid)
            RenderingServer.FreeRid(_probe);
        _probe = default;
    }
}
