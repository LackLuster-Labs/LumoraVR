// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;

namespace Lumora.Simulation.Particles;

// forces before the integrator, semi-implicit Euler, appearance after final state. inside a phase its the owners order -xlinka
public enum ParticleSimPhase
{
    Initializer = 0,

    // writes velocity / angular velocity, gravity, drag, turbulence, attractors
    Force = 100,

    // consumes velocity, integrates position and rotation
    Integrate = 200,

    // colour and size over lifetime, colour by speed, size modifiers
    Appearance = 300,

    // orientation overrides that need the final position and velocity
    Orientation = 400,

    // last-word writers into the render buffers
    Output = 500,
}

// Flags select birth values or preceding-module values. Wrong flags compound appearance each frame or discard earlier modules. - xlinka
[Flags]
public enum ParticleRenderChannel
{
    None = 0,
    Position = 1,
    Rotation = 2,
    Size = 4,
    Color = 8,
}

// what a module takes over from the system's built-in look, so that look steps back for only that -xlinka
[Flags]
public enum ParticleLookRole
{
    None = 0,

    // colour or alpha over life, by speed, by direction
    Color = 1,

    SizeOverLife = 2,

    // scales or offsets whatever size comes in
    SizeModifier = 4,

    SizeInitializer = 8,

    // shifts where the particle is drawn. worlds saved before 11-18 counted it as a look module
    Pivot = 16,
}

// SimulateChunk can run concurrently on disjoint ranges so only touch that range, no own-field writes in the loop -xlinka
public abstract class ParticleSimModule : IDisposable
{
    private int _orderOffset;

    // assigned once, on registration
    public ParticleSimulation Simulation { get; private set; } = null!;

    public bool IsActive { get; private set; } = true;

    private bool _enabled = true;

    // owner switch. disabled keeps config and private columns but drops out of every pass
    // separate from IsActive, which the core drives to resolve duplicate single-instance modules
    public bool Enabled
    {
        get => _enabled;
        set
        {
            if (value == _enabled)
                return;
            _enabled = value;
            Simulation?.MarkModuleOrderDirty();
        }
    }

    public bool IsDisposed { get; private set; }

    public int OrderOffset
    {
        get => _orderOffset;
        set
        {
            if (value == _orderOffset)
                return;
            _orderOffset = value;
            Simulation?.MarkModuleOrderDirty();
        }
    }

    public abstract ParticleSimPhase Phase { get; }

    // newborn-init order, low first. modules that OWN a column others write into, the position and rotation
    // integrators, run negative so the column exists before an initializer reaches for it
    public virtual int InitPriority => 0;

    // false where a second instance would fight the first, like the integrators
    public virtual bool AllowMultipleInstances => true;

    // false for modules with per-particle state read AND written inside SimulateChunk, or shared state there
    // one such module drops the whole system to inline execution, the alternative is an unreproducible fucking race
    public virtual bool SupportsParallelChunks => true;

    public virtual ParticleRenderChannel Consumes => ParticleRenderChannel.None;

    public virtual ParticleRenderChannel Produces => ParticleRenderChannel.None;

    public virtual ParticleLookRole LookRole => ParticleLookRole.None;

    // consumed columns no earlier module produced this frame, read from starting data not the render buffer
    public ParticleRenderChannel ReadsFromStarting { get; internal set; }

    // birth colour if nothing upstream wrote one yet
    protected Span<Lumora.Core.Math.colorHDR> SourceColors
        => (ReadsFromStarting & ParticleRenderChannel.Color) != 0 ? Simulation.StartingColors : Simulation.RenderColors;

    // same rule as SourceColors
    protected Span<Lumora.Core.Math.float3> SourceSizes
        => (ReadsFromStarting & ParticleRenderChannel.Size) != 0 ? Simulation.StartingSizes : Simulation.RenderSizes;

    // same rule as SourceColors
    protected Span<Lumora.Core.Math.floatQ> SourceRotations
        => (ReadsFromStarting & ParticleRenderChannel.Rotation) != 0 ? Simulation.StartingRotations : Simulation.RenderRotations;

    internal int InsertionIndex;

    internal void Attach(ParticleSimulation simulation)
    {
        if (Simulation != null)
            throw new InvalidOperationException("Module is already attached to a simulation");
        Simulation = simulation;
        Initialized();
    }

    internal void SetActive(bool active)
    {
        if (active == IsActive)
            return;
        IsActive = active;
        // back on over live particles is a late add, an initializer run again here scaled them a second time
        if (!active)
            TrimParticles(0);
        else if (Simulation.ParticleCount > 0)
            BackfillExistingParticles(Simulation.ParticleCount);
    }

    // once, right after attaching to a simulation
    public virtual void Initialized() { }

    // on every module set change, re-resolve module cross-references here
    public virtual void ModulesUpdated() { }

    // once per step before any emission or simulation, cache per-frame constants here
    public virtual void PrepareUpdate(float deltaTime) { }

    // may run concurrently for disjoint ranges
    public abstract void SimulateChunk(int offset, int count, float deltaTime);

    // once per step after every chunk finished, single threaded
    public virtual void PostprocessUpdate(float deltaTime) { }

    public virtual void InitializeNewParticles(int index, int count) { }

    // second newborn pass, after every module's InitializeNewParticles
    public virtual void NewParticlesInitialized(int index, int count) { }

    // late adds are normal, live-apply rebind, so size columns to the live count or SimulateChunk slices out of range
    // runs BOTH newborn passes, modules can split columns across the two. value initializers override to nothing -xlinka
    public virtual void BackfillExistingParticles(int count)
    {
        InitializeNewParticles(0, count);
        NewParticlesInitialized(0, count);
    }

    // indices are only valid for this call
    public virtual void ParticlesDying(ReadOnlySpan<int> dyingIndexes) { }

    public virtual void ParticlesRemoved(ReadOnlySpan<ParticleMove> moves, int newCount) { }

    // trims private columns to newCount, nothing moves
    public virtual void TrimParticles(int newCount) { }

    // the simulation space moved under the live particles, space switched or system rescaled, so carry any spatial
    // state this module keeps of its own through it, points by Point, vectors by Vector, orientations by Rotation
    // the shared columns are already done -xlinka
    public virtual void RebaseParticles(in ParticleRebase rebase) { }

    public virtual void CollectSubEmissionTargets(List<ParticleSimulation> targets) { }

    protected virtual void OnDispose() { }

    public void Dispose()
    {
        if (IsDisposed)
            return;
        IsDisposed = true;
        OnDispose();
        Simulation = null!;
    }
}
