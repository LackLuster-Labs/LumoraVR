// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Collections.Generic;
using Godot;

namespace Lumora.Fluids.Hooks;

public struct FluidSurfaceSource
{
    public Rid Particles;
    // particles dispatched over, dead slots get skipped
    public uint ParticleCount;
    public Rid Bonds;
    public uint BondSlots;
    // bonds stored per slot, not per stable id
    public bool BondsBySlot;
    public Rid Ids;
    public Rid IdToSlot;
    public Rid Accumulators;
    public Rid SprayParticles;
    public uint SprayCount;
    // the solver's counter words, the live count caps the dispatch on the GPU
    public Rid Counters;
    // optional current skin contacts, only surface reconstruction reads them -xlinka
    public Rid Anchors;
    public Rid Header;
    public Rid People;
    public Rid ContactIndices;
    public Rid SkinnedVertices;
    public Rid Frames;
    public bool HasSkinContacts => Anchors.IsValid && Header.IsValid && People.IsValid
        && ContactIndices.IsValid && SkinnedVertices.IsValid && Frames.IsValid && (Ids.IsValid || BondsBySlot);
    // the frame's per-origin hide words from FluidFrameBlock.HiddenOrigins, null hides nothing
    public IReadOnlyList<uint>? HiddenOrigins;
    // FluidLayout.None draws every system in the buffer
    public uint System;
    // the particles' frame to the renderer's local space
    public Transform3D ToLocal;

    // cell sort leaves particles in the first half, bonds and accumulators by stable id, partners via the id map
    // dispatched over capacity, cut to the live count on the GPU
    public static FluidSurfaceSource FromSolver(FluidGpuSolver solver)
    {
        var b = solver.Buffers;
        if (!b.Created)
            return default;
        return new FluidSurfaceSource
        {
            Particles = b[FluidGpuBuffers.Particles],
            ParticleCount = (uint)b.Capacity,
            Bonds = b[FluidGpuBuffers.Bonds],
            BondSlots = (uint)b.BondSlots,
            BondsBySlot = false,
            Ids = b[FluidGpuBuffers.Ids],
            IdToSlot = b[FluidGpuBuffers.IdToSlot],
            Accumulators = b[FluidGpuBuffers.Accumulators],
            Counters = b[FluidGpuBuffers.Counters],
            Anchors = b[FluidGpuBuffers.Anchors],
            Header = b[FluidGpuBuffers.Header],
            People = b[FluidGpuBuffers.People],
            ContactIndices = b[FluidGpuBuffers.ContactIndex],
            SkinnedVertices = b[FluidGpuBuffers.Skinned],
            Frames = b[FluidGpuBuffers.Frames],
            HiddenOrigins = solver.Block.HiddenOrigins,
            System = FluidLayout.None,
            ToLocal = Transform3D.Identity,
        };
    }
}
