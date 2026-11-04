// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Godot;
using LumoraLogger = Lumora.Core.Logging.Logger;

namespace Lumora.Fluids.Hooks;

public static class FluidGodotStart
{
    private static bool _started;

    public static bool Started => _started;

    public static void EnsureStarted()
    {
        if (_started)
            return;
        _started = true;

        string method = string.Empty;
        RenderingDevice? device = null;
        try
        {
            method = RenderingServer.GetCurrentRenderingMethod();
            device = RenderingServer.GetRenderingDevice();
        }
        catch (Exception ex)
        {
            LumoraLogger.Warn($"Fluids: renderer query failed: {ex.Message}");
        }
        FluidPlatform.Report(method, device != null);

        var gpu = FluidGpuDevice.Instance;
        if (!FluidPlatform.SimulationAllowed)
            gpu.BeginViewOnly(FluidPlatform.StandaloneReason);
        else if (device == null)
            gpu.BeginViewOnly("no RenderingDevice");
        // the device only takes calls from the thread that draws and the steps record from main at pre draw, with the
        // renderer on its own thread every call got refused while the status still said ready
        else if (!RenderingServer.IsOnRenderThread())
            gpu.BeginViewOnly("the renderer draws on its own thread");
        else if (!FluidGpuGate.Check(device, out var tier, out var reason))
            gpu.BeginViewOnly(reason);
        else
        {
            gpu.BeginGpu(device, tier);
            RenderingServer.FramePreDraw += FluidGpuDevice.OnFramePreDraw;
        }
        LumoraLogger.Log($"Fluids: {gpu.Status}");
    }
}
