// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Lumora.Core.Math;

namespace Lumora.Simulation.Particles.Modules;

public enum SubEmissionDirectionMode
{
    // authored direction, ignores the parent
    Forced,

    // direction the parent was emitted with
    InitialDirection,

    // authored direction rotated by the parent's current orientation
    Orientation,

    // parent's current travel direction, unit length
    VelocityDirection,

    // parent's current velocity including speed
    Velocity,
}

public sealed class SubEmissionParameters
{
    // null disables the sub-emitter
    public ParticleSimulation? Target;

    public bool InheritOrientation;
    public bool InheritScale;
    public bool InheritColor;
    public bool InheritLifetime;

    public SubEmissionDirectionMode DirectionMode = SubEmissionDirectionMode.Forced;
    public float3 Direction = float3.Up;

    // blend toward a random direction, 1 is fully random
    public float RandomDirectionWeight;

    public bool IsActive => Target != null;
}

// children read the parent's CURRENT render state, so a child of a dying particle spawns where the parent last was,
// not where it was born -xlinka
public abstract class SubEmitterBase : PositionModuleBase
{
    // children per event, inclusive
    public int EmitMin = 1;

    // children per event, exclusive
    public int EmitMax = 2;

    public readonly SubEmissionParameters Parameters = new();

    public override ParticleSimPhase Phase => ParticleSimPhase.Output;

    public override void CollectSubEmissionTargets(List<ParticleSimulation> targets)
    {
        if (Parameters.Target != null)
            targets.Add(Parameters.Target);
    }

    // dont assign Parameters.Target directly, the simulation caches allowed targets and an unknown one gets fuck all -xlinka
    public void SetTarget(ParticleSimulation? target)
    {
        if (ReferenceEquals(Parameters.Target, target))
            return;
        Parameters.Target = target;
        Simulation?.MarkModuleOrderDirty();
    }

    public override void SimulateChunk(int offset, int count, float deltaTime) { }

    protected SubEmissionBatch? BorrowBatch(ParticleSimulation target)
    {
        var batch = Simulation.SubEmission.BorrowBatch(target);
        if (batch != null)
        {
            batch.RotationInherited = Parameters.InheritOrientation;
            batch.SizeInherited = Parameters.InheritScale;
        }
        return batch;
    }

    // a dying parent has no life left, children would get 1 ms, so it passes on the life it was born with
    protected void SpawnFrom(SubEmissionBatch batch, int index, bool dying = false)
        => Spawn(batch, index, dying, Simulation.RenderPositions[index], false, default);

    // a child somewhere other than the parents position, like a hit point. null direction uses the shared settings
    protected void SpawnAt(SubEmissionBatch batch, int index, in float3 position, float3? direction)
        => Spawn(batch, index, false, position, direction.HasValue, direction.GetValueOrDefault());

    private void Spawn(SubEmissionBatch batch, int index, bool dying, in float3 position, bool directed, in float3 direction)
    {
        var parameters = Parameters;
        float lifetime = 1f;
        if (parameters.InheritLifetime)
            lifetime = MathF.Max(dying ? Simulation.StartingLifetimes[index] : Simulation.CurrentLifetimes[index], 1e-3f);
        var particle = new SubEmissionParticle
        {
            Position = position,
            Rotation = parameters.InheritOrientation ? Simulation.RenderRotations[index] : floatQ.Identity,
            Size = parameters.InheritScale ? Simulation.RenderSizes[index] : float3.One,
            Color = parameters.InheritColor ? Simulation.RenderColors[index] : colorHDR.White,
            Lifetime = lifetime,
        };

        var velocity = PositionModule != null ? PositionModule.Velocities[index] : float3.Zero;
        particle.Direction = directed ? direction : parameters.DirectionMode switch
        {
            SubEmissionDirectionMode.InitialDirection => Simulation.StartingDirections[index],
            SubEmissionDirectionMode.Orientation => Simulation.RenderRotations[index] * parameters.Direction,
            SubEmissionDirectionMode.VelocityDirection => velocity.Normalized,
            SubEmissionDirectionMode.Velocity => velocity,
            _ => parameters.Direction,
        };

        if (parameters.RandomDirectionWeight > 0f)
        {
            particle.Direction = ParticleMath.BlendDirection(
                particle.Direction, Simulation.Random.OnUnitSphere, parameters.RandomDirectionWeight);
        }
        batch.Add(particle);
    }

    protected int DrawEmitCount()
    {
        int min = System.Math.Max(0, EmitMin);
        int max = System.Math.Max(min, EmitMax);
        return max > min ? Simulation.Random.Range(min, max) : min;
    }
}

public sealed class ParticleBirthSubEmitter : SubEmitterBase
{
    public override void NewParticlesInitialized(int index, int count)
    {
        var target = Parameters.Target;
        if (target == null)
            return;
        var batch = BorrowBatch(target);
        if (batch == null)
            return;
        for (int i = 0; i < count; i++)
        {
            int emit = DrawEmitCount();
            for (int e = 0; e < emit; e++)
                SpawnFrom(batch, index + i);
        }
    }
}

// runs off the dying index callback before compaction, the only point the dead particles final state can still be read
public sealed class ParticleDeathSubEmitter : SubEmitterBase
{
    public override void ParticlesDying(ReadOnlySpan<int> dyingIndexes)
    {
        var target = Parameters.Target;
        if (target == null)
            return;
        var batch = BorrowBatch(target);
        if (batch == null)
            return;
        for (int i = 0; i < dyingIndexes.Length; i++)
        {
            int emit = DrawEmitCount();
            for (int e = 0; e < emit; e++)
                SpawnFrom(batch, dyingIndexes[i], dying: true);
        }
    }
}

public sealed class ParticleLifetimeSubEmitter : SubEmitterBase
{
    private readonly ParticleBuffer<float> _accumulators = new();

    // children per second per living particle
    public float Rate = 10f;

    // per-particle accumulator, can't chunk across threads
    public override bool SupportsParallelChunks => false;

    public override void InitializeNewParticles(int index, int count)
        => _accumulators.IncreaseCount(count).Fill(0f);

    public override void ParticlesRemoved(ReadOnlySpan<ParticleMove> moves, int newCount)
        => _accumulators.ApplyCompaction(moves, newCount);

    public override void TrimParticles(int newCount) => _accumulators.TrimParticles(newCount);

    public override void SimulateChunk(int offset, int count, float deltaTime)
    {
        var target = Parameters.Target;
        if (target == null || Rate <= 0f)
            return;
        var batch = BorrowBatch(target);
        if (batch == null)
            return;

        var accumulators = _accumulators.Slice(offset, count);
        float step = Rate * deltaTime;
        for (int i = 0; i < count; i++)
        {
            float accumulated = accumulators[i] + step;
            int emit = (int)accumulated;
            accumulators[i] = accumulated - emit;
            for (int e = 0; e < emit; e++)
                SpawnFrom(batch, offset + i);
        }
    }
}
