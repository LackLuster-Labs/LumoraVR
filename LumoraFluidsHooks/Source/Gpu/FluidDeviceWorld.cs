// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Lumora.Core;

namespace Lumora.Fluids.Hooks;

public sealed class FluidDeviceWorld : IFluidGpuWorld
{
    // readings older than this many drawn frames don't count
    public const int StaleFrames = 30;

    public FluidDeviceWorld(World world, FluidGpuSolver solver)
    {
        World = world;
        Solver = solver;
        Chain = new FluidChainTimer(solver.Device);
        SeedsSeen = solver.Seeds;
        Stepped = solver.Block.Sequence;
    }

    public World World { get; }

    public FluidGpuSolver Solver { get; }

    // two timestamps round the whole fluid frame, solver surfaces residue
    public FluidChainTimer Chain { get; }

    public FluidFrameBlock Block => Solver.Block;

    // last block sequence this world stepped, the FluidFramePacker.NextSubframe cursor
    public int Stepped;

    // a sub-frame ran with no surface in a background world, the next surface record re-extracts everything
    public bool SurfaceBehind = true;

    // a throwing step logs once per world, not per frame
    public bool LoggedFailure;

    // solver's Seeds as the device last saw it, a seed bumps it and wakes the world
    public long SeedsSeen;

    public long StaleReseeds { get; internal set; }

    public long Steps { get; internal set; }

    public long Repeats { get; internal set; }

    public long IdleDraws { get; internal set; }

    public long SurfaceRecords { get; internal set; }

    public long AllDirtyMarks { get; internal set; }

    public int LastSurfaceDispatches { get; internal set; }

    public double LastMainMs { get; internal set; }

    public double LastSolverMs => Solver.LastGpuMs;

    public double LastGpuMs => Chain.FreshMs(StaleFrames);

    public int LastDispatches => Solver.LastDispatches + LastSurfaceDispatches;

    public long SimulationBytes => Solver.Buffers.AllocatedBytes + (FluidLedgerKernels.Find(World)?.AllocatedBytes ?? 0)
        + (FluidSkinCollidePass.Find(World)?.AllocatedBytes ?? 0);
    public int ParticleCapacity => Solver.Buffers.Capacity;
    public string ResourceStatus => ResourceError.Length > 0 ? ResourceError : Solver.Error;
    public string ResourceError { get; internal set; } = string.Empty;

    public bool SmallPath => Solver.SmallPath;

    public bool Closed { get; private set; }

    // seeds placed straight into the solver via Seed below
    public long Seeds { get; private set; }

    public void Submit() => Solver.Submit();

    // a seed is no command and the last summary may say all sleep, without the wake seeded fluid never steps
    public void Seed(ReadOnlySpan<FluidParticle> particles, ReadOnlySpan<FluidBond> bonds, ReadOnlySpan<FluidAnchor> anchors, int capacity = 0)
    {
        Solver.Seed(particles, bonds, anchors, capacity);
        SeedsSeen = Solver.Seeds;
        Seeds++;
        FluidSpace.Find(World)?.Wake();
    }

    public bool TryTakeSummary(out FluidSummaryView summary) => Solver.TryTakeSummary(out summary);

    public void ReturnSummary(FluidSummaryView summary) => Solver.ReturnSummary(summary);

    public void Dispose()
    {
        if (Closed)
            return;
        Closed = true;
        Solver.Dispose();
    }
}
