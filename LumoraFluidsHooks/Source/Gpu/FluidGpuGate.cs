// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Godot;
using LumoraEngine = Lumora.Core.Engine;

namespace Lumora.Fluids.Hooks;

// main thread, once. failing any part = view only for the session
// Android and the standalone Frame never simulate, about 0.6 ms of GPU to spare and the least trusted compute drivers
// going
// storage-buffer floor = most bound in one kernel, frame end A declares 23, Vulkan guarantees a pathetic 4
// every compute shader has to import as SPIR-V or pipeline creation shits itself mid-world -xlinka
public static class FluidGpuGate
{
    public const int MinStorageBuffers = 23;
    public const int MinSharedMemory = 16 * 1024;
    public const int MinWorkgroupSizeX = 128;
    public const string ComputeFolder = "res://Modules/Fluids/Compute";

    // filled by Check, for the calibration run and the inspector
    public static string GpuName { get; private set; } = string.Empty;

    public static string DriverVersion { get; private set; } = string.Empty;

    public static bool Integrated { get; private set; }

    public static int KernelsChecked { get; private set; }

    public static bool Calibrated { get; private set; }

    public static bool Check(RenderingDevice device, out FluidGpuTier tier, out string reason)
    {
        tier = FluidGpuTier.None;
        reason = string.Empty;

        // call 1, these platforms only draw and never simulate however capable the device looks
        if (!FluidPlatform.SimulationAllowed)
        {
            reason = FluidPlatform.StandaloneReason;
            return false;
        }
        if (device == null)
        {
            reason = "no RenderingDevice";
            return false;
        }

        ulong storage = device.LimitGet(RenderingDevice.Limit.MaxStorageBuffersPerShaderStage);
        ulong shared = device.LimitGet(RenderingDevice.Limit.MaxComputeSharedMemorySize);
        ulong sizeX = device.LimitGet(RenderingDevice.Limit.MaxComputeWorkgroupSizeX);
        if (!CheckLimits(storage, shared, sizeX, out reason))
            return false;
        if (!CheckKernels(out reason))
            return false;

        ReadAdapter();
        tier = AutoTier();
        return true;
    }

    private static bool CheckLimits(ulong storageBuffers, ulong sharedMemory, ulong workgroupSizeX, out string reason)
    {
        if (storageBuffers < MinStorageBuffers)
            reason = $"{storageBuffers} storage buffers per stage, needs {MinStorageBuffers}";
        else if (sharedMemory < MinSharedMemory)
            reason = $"{sharedMemory} B of shared memory, needs {MinSharedMemory}";
        else if (workgroupSizeX < MinWorkgroupSizeX)
            reason = $"workgroups {workgroupSizeX} wide, needs {MinWorkgroupSizeX}";
        else
            reason = string.Empty;
        return reason.Length == 0;
    }

    // folder listed through the resource loader, which reports source names in an export too
    // the gate follows whatever kernels the module ships, no hand list to go stale
    private static bool CheckKernels(out string reason)
    {
        reason = string.Empty;
        KernelsChecked = 0;
        string[] entries;
        try
        {
            entries = ResourceLoader.ListDirectory(ComputeFolder);
        }
        catch (Exception ex)
        {
            reason = $"compute folder unreadable: {ex.Message}";
            return false;
        }
        foreach (var entry in entries)
        {
            if (!entry.EndsWith(".glsl", StringComparison.OrdinalIgnoreCase))
                continue;
            string path = ComputeFolder + "/" + entry;
            var file = ResourceLoader.Load<RDShaderFile>(path);
            var spirv = file?.GetSpirV();
            if (spirv == null)
            {
                reason = $"kernel {entry} did not load";
                return false;
            }
            string error = spirv.CompileErrorCompute ?? string.Empty;
            if (error.Length > 0)
            {
                reason = $"kernel {entry} did not compile";
                return false;
            }
            KernelsChecked++;
        }
        if (KernelsChecked == 0)
        {
            reason = "no compute kernels shipped";
            return false;
        }
        return true;
    }

    private static void ReadAdapter()
    {
        try
        {
            GpuName = RenderingServer.GetVideoAdapterName();
            var driver = OS.GetVideoAdapterDriverInfo();
            DriverVersion = driver != null && driver.Length > 1 ? driver[1] : string.Empty;
            Integrated = RenderingServer.GetVideoAdapterType() == RenderingDevice.DeviceType.IntegratedGpu;
        }
        catch (Exception)
        {
            GpuName = string.Empty;
            DriverVersion = string.Empty;
            Integrated = false;
        }
    }

    public static FluidGpuTier AutoTier()
    {
        var calibration = FluidCalibration.LoadFor(GpuName, DriverVersion);
        Calibrated = calibration != null;
        if (calibration != null)
            return calibration.PickTier();
        return LumoraEngine.IsStandaloneHeadset ? FluidGpuTier.Standalone : FluidQuality.InitialTier(Integrated);
    }
}
