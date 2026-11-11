// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Lumora.Core.Math;

namespace Lumora.Simulation.Particles.Modules;

// settings only, the position integrator casts the rays as it moves each particle. one ray per particle per step plus
// one per bounce, nothing without this module -xlinka
public sealed class ParticleCollisionModule : ParticleSimModule
{
    private bool _threadSafe;

    public IParticleCollisionRaycaster? Raycaster;

    // speed kept on a bounce, 0 sticks, 1 fully elastic
    public float BounceRatio;

    // fraction of total lifetime lost per hit, 1 kills on contact
    public float LifetimeLossRatio;

    // false for a raycaster only one thread can call, then the system runs its chunks inline
    public bool RaycasterIsThreadSafe
    {
        get => _threadSafe;
        set
        {
            if (value == _threadSafe)
                return;
            _threadSafe = value;
            Simulation?.MarkModuleOrderDirty();
        }
    }

    public override ParticleSimPhase Phase => ParticleSimPhase.Integrate;

    public override bool AllowMultipleInstances => false;

    public override bool SupportsParallelChunks => _threadSafe;

    public override void SimulateChunk(int offset, int count, float deltaTime) { }
}

public enum ImpactSpawnDirection
{
    // shared sub-emitter direction settings, read off the parent after its bounce
    Settings,

    // straight out of the surface, unit length
    SurfaceNormal,

    // parent's incoming velocity mirrored off the surface, speed kept
    Bounce,
}

// reads the hits the integrator recorded this step. single threaded after all chunks so the batch is never shared
// between threads
public sealed class ImpactSubEmitter : SubEmitterBase
{
    // children start this far off the surface or the first step hits it again
    private const float SurfaceGap = 1e-3f;

    public ImpactSpawnDirection DirectionSource = ImpactSpawnDirection.SurfaceNormal;

    public override void PostprocessUpdate(float deltaTime)
    {
        var target = Parameters.Target;
        var integrator = PositionModule;
        if (target == null || integrator == null)
            return;
        var flags = integrator.HitFlags;
        int live = System.Math.Min(flags.Length, Simulation.ParticleCount);
        if (live == 0)
            return;
        var points = integrator.HitPoints;
        var normals = integrator.HitNormals;
        var incoming = integrator.HitVelocities;

        SubEmissionBatch? batch = null;
        for (int i = 0; i < live; i++)
        {
            if (flags[i] == 0)
                continue;
            if (batch == null)
            {
                batch = BorrowBatch(target);
                if (batch == null)
                    return;
            }
            var normal = normals[i];
            var at = points[i] + normal * SurfaceGap;
            int emit = DrawEmitCount();
            for (int e = 0; e < emit; e++)
            {
                switch (DirectionSource)
                {
                    case ImpactSpawnDirection.SurfaceNormal:
                        SpawnAt(batch, i, at, normal);
                        break;
                    case ImpactSpawnDirection.Bounce:
                        SpawnAt(batch, i, at, float3.Reflect(incoming[i], normal));
                        break;
                    default:
                        SpawnAt(batch, i, at, null);
                        break;
                }
            }
        }
    }
}
