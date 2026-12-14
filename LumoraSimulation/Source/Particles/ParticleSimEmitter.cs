// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Lumora.Core.Math;

namespace Lumora.Simulation.Particles;

public abstract class ParticleSimEmitter : IDisposable
{
    public ParticleSimulation Simulation { get; private set; } = null!;

    public bool IsDisposed { get; private set; }

    // what the owner asks for this update, consumed on the step that emits
    public int WantsToEmitCount { get; set; }

    // asks from updates that ran no step, emitted on the next one that does
    internal int Carried;

    public abstract bool InitializesRotations { get; }
    public abstract bool InitializesLifetimes { get; }
    public abstract bool InitializesDirections { get; }
    public abstract bool InitializesColors { get; }
    public abstract bool InitializesSizes { get; }

    // returns how many entries were written, can be fewer than asked for, a mesh emitter with no mesh writes nothing
    // the core trims the difference
    public abstract int Emit(
        int count,
        Span<float3> positions,
        Span<floatQ> rotations,
        Span<float3> directions,
        Span<colorHDR> colors,
        Span<float3> sizes,
        Span<float> lifetimes);

    internal void Attach(ParticleSimulation simulation)
    {
        if (Simulation != null)
            throw new InvalidOperationException("Emitter is already attached to a simulation");
        Simulation = simulation;
    }

    public void Dispose()
    {
        if (IsDisposed)
            return;
        IsDisposed = true;
        Simulation = null!;
    }
}

public abstract class TransformableSimEmitter : ParticleSimEmitter
{
    // shape-local to simulation-local, identity puts the shape at the origin
    public float4x4 Transform = float4x4.Identity;

    protected float3 TransformPoint(in float3 point) => Transform.MultiplyPoint(point);

    protected float3 TransformVector(in float3 vector) => Transform.MultiplyVector(vector);

    protected float3 TransformDirection(in float3 direction)
    {
        var v = Transform.MultiplyVector(direction);
        float len = v.Length;
        return len > 1e-6f ? v * (direction.Length / len) : v;
    }
}
