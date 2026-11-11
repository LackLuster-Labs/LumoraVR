// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Math;

namespace Lumora.Simulation.Particles;

// particle collision probe result, simulation-local space
public readonly struct ParticleRayHit
{
    public readonly float3 Point;
    public readonly float3 Normal;

    // distance along the probe, negative on no hit
    public readonly float Distance;

    // collider index as the back end numbers them, -1 when unknown
    public readonly int Collider;

    // struck surface velocity at the hit, same space as the hit. zero for static surfaces
    public readonly float3 SurfaceVelocity;

    // sheet hit from either face, mesh or lone triangle, normal faces the probe
    // nothing is inside a sheet so a probe crossing one before the particles own position was already leaving it
    public readonly bool TwoSided;

    public static readonly ParticleRayHit NoHit = new(float3.Zero, float3.Up, -1f);

    public ParticleRayHit(in float3 point, in float3 normal, float distance)
    {
        Point = point;
        Normal = normal;
        Distance = distance;
        Collider = -1;
        SurfaceVelocity = float3.Zero;
        TwoSided = false;
    }

    public ParticleRayHit(in float3 point, in float3 normal, float distance, int collider, in float3 surfaceVelocity, bool twoSided = false)
    {
        Point = point;
        Normal = normal;
        Distance = distance;
        Collider = collider;
        SurfaceVelocity = surfaceVelocity;
        TwoSided = twoSided;
    }

    public bool IsHit => Distance >= 0f;
}

// host-supplied, the simulation doesn't know its world. origin, direction and hit are all SIMULATION-LOCAL
// world-space physics wraps in ParticleSpaceRaycaster below
public interface IParticleCollisionRaycaster
{
    ParticleRayHit RaycastParticle(in float3 origin, in float3 direction, float distance);
}

// world-space back end, origin and hit in world space, unit direction, distance in metres. wrap in
// ParticleSpaceRaycaster for a simulation
public interface IParticleWorldRaycaster
{
    ParticleRayHit RaycastWorld(in float3 origin, in float3 direction, float distance);
}

// one simulation's probes through a world-space back end, whichever space the simulation runs in. reads the
// simulation's transforms, which are set before a step and never during one, so concurrent chunks can share it -xlinka
public sealed class ParticleSpaceRaycaster : IParticleCollisionRaycaster
{
    private readonly ParticleSimulation _simulation;

    public IParticleWorldRaycaster World { get; }

    public ParticleSpaceRaycaster(ParticleSimulation simulation, IParticleWorldRaycaster world)
    {
        _simulation = simulation;
        World = world;
    }

    public ParticleRayHit RaycastParticle(in float3 origin, in float3 direction, float distance)
    {
        var toWorld = _simulation.GlobalTransform;
        var start = toWorld.MultiplyPoint(origin);
        var reach = toWorld.MultiplyVector(direction * distance);
        float length = reach.Length;
        if (!(length > 1e-9f))
            return ParticleRayHit.NoHit;

        var hit = World.RaycastWorld(start, reach / length, length);
        if (!hit.IsHit)
            return ParticleRayHit.NoHit;

        // a normal goes back through the transpose of the forward matrix not its inverse, that keeps it square to the
        // surface under a stretched system slot
        var toSimulation = _simulation.WorldToSimulation;
        var point = toSimulation.MultiplyPoint(hit.Point);
        var normal = toWorld.Transposed.MultiplyVector(hit.Normal);
        float normalLength = normal.Length;
        normal = normalLength > 1e-12f ? normal / normalLength : float3.Up;
        var surface = hit.SurfaceVelocity;
        if (surface.x != 0f || surface.y != 0f || surface.z != 0f)
            surface = toSimulation.MultiplyVector(surface);
        return new ParticleRayHit(point, normal, hit.Distance * (distance / length), hit.Collider, surface, hit.TwoSided);
    }
}
