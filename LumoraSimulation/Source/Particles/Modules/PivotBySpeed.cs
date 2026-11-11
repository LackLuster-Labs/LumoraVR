// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Lumora.Core.Math;

namespace Lumora.Simulation.Particles.Modules;

// render position is the integrators state, take the old pivot offset off before adding the next or it gets integrated as fucking velocity - xlinka
public sealed class PivotBySpeed : PositionModuleBase
{
    private readonly ParticleBuffer<float3> _shown = new();

    // offset per m/s of speed. forward by default, the axis a stretched billboard grows along
    public float3 BaseOffset = float3.Forward;

    public float3 ClampMin = new float3(float.NegativeInfinity, float.NegativeInfinity, float.NegativeInfinity);
    public float3 ClampMax = new float3(float.PositiveInfinity, float.PositiveInfinity, float.PositiveInfinity);

    // after the integrator and any orientation override, the offset is in the rotation this frame ended on
    public override ParticleSimPhase Phase => ParticleSimPhase.Output;
    public override ParticleRenderChannel Consumes => ParticleRenderChannel.Position | ParticleRenderChannel.Rotation;
    public override ParticleRenderChannel Produces => ParticleRenderChannel.Position;
    public override ParticleLookRole LookRole => ParticleLookRole.Pivot;

    public override void InitializeNewParticles(int index, int count)
        => _shown.IncreaseCount(count).Fill(float3.Zero);

    public override void SimulateChunk(int offset, int count, float deltaTime)
    {
        var target = Simulation.RenderPositions.Slice(offset, count);
        var shown = _shown.Slice(offset, count);

        // no integrator, no velocities, so the particle goes back to its real position
        if (PositionModule == null)
        {
            for (int i = 0; i < count; i++)
            {
                target[i] -= shown[i];
                shown[i] = float3.Zero;
            }
            return;
        }

        var rotations = SourceRotations.Slice(offset, count);
        var velocities = PositionModule.Velocities.Slice(offset, count);

        for (int i = 0; i < count; i++)
        {
            float speed = velocities[i].Length;
            var pivot = new float3(
                ParticleMath.Clamp(speed * BaseOffset.x, ClampMin.x, ClampMax.x),
                ParticleMath.Clamp(speed * BaseOffset.y, ClampMin.y, ClampMax.y),
                ParticleMath.Clamp(speed * BaseOffset.z, ClampMin.z, ClampMax.z));

            var shift = rotations[i] * pivot;
            target[i] += shift - shown[i];
            shown[i] = shift;
        }
    }

    public override void ParticlesRemoved(ReadOnlySpan<ParticleMove> moves, int newCount)
        => _shown.ApplyCompaction(moves, newCount);

    // also the switch off path, trim to 0 over live particles, they go back to their unshifted positions
    public override void TrimParticles(int newCount)
    {
        TakeBack(newCount);
        _shown.TrimParticles(newCount);
    }

    protected override void OnDispose() => TakeBack(0);

    // the shift is already inside the rebased position, rebase it too so taking it back lands on the real one
    public override void RebaseParticles(in ParticleRebase rebase) => rebase.Vectors(_shown.Live);

    private void TakeBack(int from)
    {
        var simulation = Simulation;
        if (simulation == null)
            return;
        int live = System.Math.Min(_shown.Count, simulation.ParticleCount);
        if (from >= live)
            return;
        var positions = simulation.RenderPositions;
        var shown = _shown.Live;
        for (int i = from; i < live; i++)
            positions[i] -= shown[i];
    }
}
