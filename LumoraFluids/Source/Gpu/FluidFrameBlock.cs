// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Collections.Generic;

namespace Lumora.Fluids;

// packed in late update, read at the next FramePreDraw on the same thread under Safe so it never crosses threads
// shapes upload only when Changed is set, everything BeginFrame clears gets rebuilt and uploaded each stepped frame
// 10 Hz background world adds Delta to PendingSeconds, device runs one sub-frame of at most 1/30 s per draw -xlinka
public sealed class FluidFrameBlock
{
    public FluidFrameHeader Header;

    // bumped by Submit, the device only steps a sequence it hasn't stepped yet
    public int Sequence;

    // s, World.Time.Delta not simulated yet
    public double PendingSeconds;

    public bool Focused;

    // every system asleep and no wake box this frame, the device records nothing for this world
    public bool Asleep;

    // shapes, kept between frames
    public readonly List<FluidSystemRecord> Systems = new();
    public bool SystemsChanged;
    public readonly List<FluidSubstanceRecord> Substances = new();
    public bool SubstancesChanged;
    public readonly List<FluidTriangle> Triangles = new();
    public readonly List<FluidTriangleGridHeader> TriangleGrids = new();
    public readonly List<FluidGridCell> TriangleGridCells = new();
    public readonly List<uint> TriangleGridIndices = new();
    public bool TrianglesChanged;
    public readonly List<FluidContactVertex> ContactVertices = new();
    // three per triangle, into ContactVertices
    public readonly List<uint> ContactIndices = new();
    public readonly List<FluidBlendDelta> BlendDeltas = new();
    public bool ContactMeshesChanged;
    public readonly List<uint> HiddenOrigins = new();
    public bool HiddenOriginsChanged;

    // rebuilt every frame
    public readonly List<FluidFrameRecord> Frames = new();
    public readonly List<FluidGpuCommand> Commands = new();
    public readonly List<FluidColliderRecord> Colliders = new();
    public readonly List<FluidForceRecord> Forces = new();
    public readonly List<FluidPersonRecord> People = new();
    public readonly List<FluidBoneRecord> Bones = new();
    public readonly List<FluidProxyRecord> Proxies = new();
    // blendshape weights, indexed by FluidBlendDelta's shape field
    public readonly List<float> BlendWeights = new();
    public readonly List<FluidResidueBone> ResidueBones = new();
    public readonly List<FluidSpotRecord> Spots = new();
    public readonly List<FluidSoftSphere> SoftSpheres = new();
    public readonly List<FluidLedgerEntry> LedgerChanges = new();
    public readonly List<FluidQuerySphere> Queries = new();

    public void BeginFrame()
    {
        Frames.Clear();
        Commands.Clear();
        Colliders.Clear();
        Forces.Clear();
        People.Clear();
        Bones.Clear();
        Proxies.Clear();
        BlendWeights.Clear();
        ResidueBones.Clear();
        Spots.Clear();
        SoftSpheres.Clear();
        LedgerChanges.Clear();
        Queries.Clear();
        Asleep = false;
    }

    // after the device uploads the shapes, so the next frame only sends changes
    public void ClearChanged()
    {
        SystemsChanged = false;
        SubstancesChanged = false;
        TrianglesChanged = false;
        ContactMeshesChanged = false;
        HiddenOriginsChanged = false;
    }
}
