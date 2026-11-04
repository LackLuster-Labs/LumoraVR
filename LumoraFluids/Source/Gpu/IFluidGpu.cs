// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core;

namespace Lumora.Fluids;

// null FluidGpu.Current means view only - xlinka
// called on the world thread, also the main/render thread under Safe - xlinka
public interface IFluidGpu
{
    FluidGpuPath Path { get; }

    FluidGpuTier Tier { get; }

    // XR active, or at least 27 frames drawn in the last second
    // a minimized desktop window stops drawing and freezes the sim while still looking focused, fucking brilliant, so
    // keeper candidacy needs this bit in FluidPerson.Gpu
    bool DrawingInRealTime { get; }

    // one line for the inspector and log, e.g. "GPU ready (Forward+, High)" or "view only (Android)"
    string Status { get; }

    // made on first use, null while Path isn't Gpu
    IFluidGpuWorld? Open(World world);

    // frees the world's GPU buffers immediately, World.WhenDestroyed calls it
    void Close(World world);
}
