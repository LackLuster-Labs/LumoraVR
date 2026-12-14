// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Fluids;

// null disables local simulation including on headless hosts - xlinka
public static class FluidGpu
{
    public static IFluidGpu? Current { get; set; }

    public static bool CanSimulate => Current is { Path: FluidGpuPath.Gpu };

    public static FluidGpuPath Path => Current?.Path ?? FluidGpuPath.ViewOnly;

    public static FluidGpuPath DrawPath => Current switch
    {
        null => FluidGpuPath.Pending,
        { Path: FluidGpuPath.Gpu, Tier: FluidGpuTier.None } => FluidGpuPath.ViewOnly,
        { } current => current.Path,
    };
}
