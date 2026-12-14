// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;

namespace Lumora.Fluids;

// the world thread packs Block in late update and calls Submit. the device steps once at the next drawn frame with a
// new block, a stray draw with no new block steps nothing
// the summary comes back two frames later into a queue FluidSpaceDriver drains on its next update -xlinka
public interface IFluidGpuWorld : IDisposable
{
    FluidFrameBlock Block { get; }

    // block is packed, step it at the next drawn frame
    void Submit();

    // oldest summary since the last take. hand it back with ReturnSummary in the same update
    bool TryTakeSummary(out FluidSummaryView summary);

    void ReturnSummary(FluidSummaryView summary);

    // ms for the whole fluid chain between its two timestamps, two frames late. 0 until one lands
    double LastGpuMs { get; }

    int LastDispatches { get; }

    long SimulationBytes => 0;
    int ParticleCapacity => 0;
    string ResourceStatus => string.Empty;

    // true when the one-workgroup path ran, sort substeps and frame end all in one dispatch
    bool SmallPath { get; }

    // a simulation without its own value reports the device's
    FluidGpuTier Tier => FluidGpu.Current?.Tier ?? FluidGpuTier.None;

    bool DrawingInRealTime => FluidGpu.Current?.DrawingInRealTime ?? false;
}
