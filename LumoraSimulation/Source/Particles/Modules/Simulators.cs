// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Lumora.Core.Math;

namespace Lumora.Simulation.Particles.Modules;

// Pad both ray ends to avoid ambiguous self-hits when a particle lies on a surface. - xlinka
public sealed class PositionSimulatorModule : ParticleSimModule
{
    // ray start/end padding, clears surface self-hits without being visible
    private const float RaycastTolerance = 1e-4f;

    // probes per particle per step, the first plus one per bounce
    private const int MaxLegs = 4;

    private readonly ParticleBuffer<float3> _velocities = new();

    // hit columns, kept only while an impact sub-emitter is listening. written per particle in the chunk, read after
    private readonly ParticleBuffer<byte> _hitFlags = new();
    private readonly ParticleBuffer<float3> _hitPoints = new();
    private readonly ParticleBuffer<float3> _hitNormals = new();
    private readonly ParticleBuffer<float3> _hitVelocities = new();
    private readonly ParticleBuffer<int> _hitColliders = new();
    private bool _recordHits;
    private ParticleCollisionModule? _collision;

    // null passes through everything. a collision module overrides it
    public IParticleCollisionRaycaster? CollisionRaycaster;

    // speed kept on a bounce, 0 sticks, 1 fully elastic
    public float CollisionBounceRatio;

    // fraction of total lifetime lost per collision, 1 kills on contact
    public float CollisionLifetimeLossRatio;

    public override ParticleSimPhase Phase => ParticleSimPhase.Integrate;

    public override bool AllowMultipleInstances => false;

    public override ParticleRenderChannel Produces => ParticleRenderChannel.Position;

    // runs first in the newborn pass so speed initializers have a velocity column to write
    public override int InitPriority => -100;

    // force modules write here
    public Span<float3> Velocities => _velocities.AsSpan();

    // 1 where the particle hit a surface this step. empty unless an impact sub-emitter is attached
    public ReadOnlySpan<byte> HitFlags => _hitFlags.Live;

    // sim space, valid where HitFlags is 1
    public ReadOnlySpan<float3> HitPoints => _hitPoints.Live;

    public ReadOnlySpan<float3> HitNormals => _hitNormals.Live;

    // velocity before the bounce
    public ReadOnlySpan<float3> HitVelocities => _hitVelocities.Live;

    // collider index from the collision back end, -1 when it doesn't give one
    public ReadOnlySpan<int> HitColliders => _hitColliders.Live;

    public override void ModulesUpdated()
    {
        base.ModulesUpdated();
        _collision = Simulation.TryGetModule<ParticleCollisionModule>();
        bool record = Simulation.TryGetModule<ImpactSubEmitter>() != null;
        if (record == _recordHits)
            return;
        _recordHits = record;
        _hitFlags.Clear();
        _hitPoints.Clear();
        _hitNormals.Clear();
        _hitVelocities.Clear();
        _hitColliders.Clear();
        if (record && Simulation.ParticleCount > 0)
            GrowHits(Simulation.ParticleCount);
    }

    private void GrowHits(int count)
    {
        _hitFlags.IncreaseCount(count).Fill(0);
        _hitPoints.IncreaseCount(count);
        _hitNormals.IncreaseCount(count);
        _hitVelocities.IncreaseCount(count);
        _hitColliders.IncreaseCount(count);
    }

    public override void InitializeNewParticles(int index, int count)
    {
        var target = _velocities.IncreaseCount(count);
        Simulation.StartingDirections.Slice(index, count).CopyTo(target);
        if (_recordHits)
            GrowHits(count);
    }

    public override void SimulateChunk(int offset, int count, float deltaTime)
    {
        var positions = Simulation.RenderPositions.Slice(offset, count);
        var velocities = _velocities.Slice(offset, count);
        var collision = _collision;
        var raycaster = collision != null ? collision.Raycaster : CollisionRaycaster;
        bool record = _recordHits;
        var flags = record ? _hitFlags.Slice(offset, count) : default;

        if (raycaster == null)
        {
            for (int i = 0; i < count; i++)
                positions[i] += velocities[i] * deltaTime;
            if (record)
                flags.Fill(0);
            return;
        }

        var lifetimes = Simulation.CurrentLifetimes.Slice(offset, count);
        var startingLifetimes = Simulation.StartingLifetimes.Slice(offset, count);
        float bounce = collision != null ? collision.BounceRatio : CollisionBounceRatio;
        float lifetimeLoss = collision != null ? collision.LifetimeLossRatio : CollisionLifetimeLossRatio;
        var hitPoints = record ? _hitPoints.Slice(offset, count) : default;
        var hitNormals = record ? _hitNormals.Slice(offset, count) : default;
        var hitVelocities = record ? _hitVelocities.Slice(offset, count) : default;
        var hitColliders = record ? _hitColliders.Slice(offset, count) : default;

        for (int i = 0; i < count; i++)
        {
            if (record)
                flags[i] = 0;
            var step = velocities[i] * deltaTime;
            float distance = step.Length;
            if (distance < 1e-8f)
                continue;
            var at = positions[i];
            int legs = 0;
            float back = RaycastTolerance;

            // rest of the step after a bounce gets its own probe. off a floor into a wall or skipping along a bumpy
            // mesh
            // an unprobed second leg goes straight through whatever the first probe missed -xlinka
            while (true)
            {
                var direction = step / distance;
                var hit = raycaster.RaycastParticle(
                    at - direction * back,
                    direction,
                    distance + back + RaycastTolerance);

                if (!hit.IsHit)
                {
                    at += step;
                    break;
                }

                float travelled = hit.Distance - back;
                var surface = hit.SurfaceVelocity;
                bool moving = surface.x != 0f || surface.y != 0f || surface.z != 0f;
                if (back > 0f ? travelled < 0f : hit.Distance < RaycastTolerance * 0.5f)
                {
                    // started inside or right on the surface. leaving is fine, entering isnt
                    // a still sheet crossed behind the particle was being left, from the far side the last probe
                    // would have stopped it
                    // since it reaches as far past its end. a moving surface reports the path in its own frame so a
                    // hit on one is always an entry
                    if (!moving && (hit.TwoSided || float3.Dot(direction, hit.Normal) > -0.01f))
                    {
                        // probe stopped on the surface its leaving, probe again from the real position for the rest
                        // of the step
                        if (back > 0f)
                        {
                            back = 0f;
                            continue;
                        }
                        at += step;
                        break;
                    }
                    travelled = 0f;
                }

                if (record && legs == 0)
                {
                    flags[i] = 1;
                    hitPoints[i] = hit.Point;
                    hitNormals[i] = hit.Normal;
                    hitVelocities[i] = velocities[i];
                    hitColliders[i] = hit.Collider;
                }

                var reflected = float3.Reflect(direction, hit.Normal);
                if (moving)
                {
                    // off a moving surface it bounces at its speed relative to the surface then rides along with it
                    // if its already pulling away, a turning surface the steps straight line cut into, it keeps its speed
                    var relative = velocities[i] - surface;
                    velocities[i] = float3.Dot(relative, hit.Normal) < 0f
                        ? float3.Reflect(relative, hit.Normal) * bounce + surface
                        : velocities[i];
                }
                else
                {
                    velocities[i] = reflected * (velocities[i].Length * bounce);
                }
                if (lifetimeLoss > 0f)
                    lifetimes[i] -= lifetimeLoss * startingLifetimes[i];

                float remaining = (distance - travelled) * bounce;
                at = hit.Point + hit.Normal * RaycastTolerance;
                // remainder too short to probe or out of legs, stop just off the hit. nothing moves unprobed
                // a hair along the bounce from a seam is a hair into the collider the other side, ffs
                if (remaining <= RaycastTolerance * 2f || ++legs >= MaxLegs)
                    break;
                step = reflected * remaining;
                distance = remaining;
                back = RaycastTolerance;
            }
            positions[i] = at;
        }
    }

    public override void ParticlesRemoved(ReadOnlySpan<ParticleMove> moves, int newCount)
    {
        _velocities.ApplyCompaction(moves, newCount);
        if (!_recordHits)
            return;
        _hitFlags.ApplyCompaction(moves, newCount);
        _hitPoints.ApplyCompaction(moves, newCount);
        _hitNormals.ApplyCompaction(moves, newCount);
        _hitVelocities.ApplyCompaction(moves, newCount);
        _hitColliders.ApplyCompaction(moves, newCount);
    }

    public override void TrimParticles(int newCount)
    {
        _velocities.TrimParticles(newCount);
        if (!_recordHits)
            return;
        _hitFlags.TrimParticles(System.Math.Min(newCount, _hitFlags.Count));
        _hitPoints.TrimParticles(System.Math.Min(newCount, _hitPoints.Count));
        _hitNormals.TrimParticles(System.Math.Min(newCount, _hitNormals.Count));
        _hitVelocities.TrimParticles(System.Math.Min(newCount, _hitVelocities.Count));
        _hitColliders.TrimParticles(System.Math.Min(newCount, _hitColliders.Count));
    }

    // velocity is a vector in the simulation's space, so it turns and rescales with it
    public override void RebaseParticles(in ParticleRebase rebase) => rebase.Vectors(_velocities.Live);
}

// owns the angular velocity column and integrates it into the render rotation
public sealed class RotationSimulatorModule : ParticleSimModule
{
    private readonly ParticleBuffer<float3> _angularVelocities = new();
    private readonly ParticleBuffer<floatQ> _rotations = new();

    public override ParticleSimPhase Phase => ParticleSimPhase.Integrate;

    public override bool AllowMultipleInstances => false;

    public override ParticleRenderChannel Produces => ParticleRenderChannel.Rotation;

    public override int InitPriority => -100;

    // rad/s per axis, angular force modules write here
    public Span<float3> AngularVelocities => _angularVelocities.AsSpan();

    public override void InitializeNewParticles(int index, int count)
        => _angularVelocities.IncreaseCount(count).Fill(float3.Zero);

    public override void NewParticlesInitialized(int index, int count)
    {
        var target = _rotations.IncreaseCount(count);
        Simulation.StartingRotations.Slice(index, count).CopyTo(target);
    }

    public override void SimulateChunk(int offset, int count, float deltaTime)
    {
        var angular = _angularVelocities.Slice(offset, count);
        var rotations = _rotations.Slice(offset, count);
        var render = Simulation.RenderRotations.Slice(offset, count);

        for (int i = 0; i < count; i++)
        {
            var velocity = angular[i];
            float speed = velocity.Length;
            if (speed > 1e-6f)
            {
                var delta = floatQ.AxisAngleRad(velocity / speed, speed * deltaTime);
                rotations[i] = (rotations[i] * delta).Normalized;
            }
            render[i] = rotations[i];
        }
    }

    public override void ParticlesRemoved(ReadOnlySpan<ParticleMove> moves, int newCount)
    {
        _angularVelocities.ApplyCompaction(moves, newCount);
        _rotations.ApplyCompaction(moves, newCount);
    }

    public override void TrimParticles(int newCount)
    {
        _angularVelocities.TrimParticles(newCount);
        _rotations.TrimParticles(newCount);
    }

    // angular velocity is in the particle's own frame and needs nothing, only the orientation turns
    public override void RebaseParticles(in ParticleRebase rebase) => rebase.Rotations(_rotations.Live);
}

public abstract class PositionModuleBase : ParticleSimModule
{
    protected PositionSimulatorModule? PositionModule { get; private set; }

    public override void ModulesUpdated()
    {
        base.ModulesUpdated();
        PositionModule = Simulation.TryGetModule<PositionSimulatorModule>();
    }
}

public abstract class RotationModuleBase : ParticleSimModule
{
    protected RotationSimulatorModule? RotationModule { get; private set; }

    public override void ModulesUpdated()
    {
        base.ModulesUpdated();
        RotationModule = Simulation.TryGetModule<RotationSimulatorModule>();
    }
}
