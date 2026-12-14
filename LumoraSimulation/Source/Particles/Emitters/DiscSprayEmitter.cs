// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Lumora.Core.Math;

namespace Lumora.Simulation.Particles.Emitters;

// writes FINAL velocity in units per second not a direction, so the spray widens with distance not speed -xlinka
// Transform places the disc in the simulation, identity while the simulation is the systems own space
public sealed class DiscSprayEmitter : TransformableSimEmitter
{
    // disc radius on X and Z, Y ignored
    public float3 Extents = new float3(1f, 0f, 1f);

    public float SpawnHeight;

    // upward speed, before variance
    public float Speed = 1f;

    public float SpeedVariance;

    // horizontal scatter, units/s, symmetric on X and Z
    public float Spread;

    public float Lifetime = 1f;

    public float LifetimeVariance;

    public override bool InitializesRotations => false;
    public override bool InitializesLifetimes => true;
    public override bool InitializesDirections => true;
    public override bool InitializesColors => false;
    public override bool InitializesSizes => false;

    public override int Emit(int count, Span<float3> positions, Span<floatQ> rotations, Span<float3> directions,
        Span<colorHDR> colors, Span<float3> sizes, Span<float> lifetimes)
    {
        var random = Simulation.Random;
        var extents = Extents;
        float spread = Spread;

        for (int i = 0; i < count; i++)
        {
            float angle = random.Value * MathF.PI * 2f;
            // sqrt of a uniform draw so the disc doesn't clump at the centre
            float radius = MathF.Sqrt(random.Value);
            positions[i] = new float3(
                MathF.Cos(angle) * extents.x * radius,
                SpawnHeight,
                MathF.Sin(angle) * extents.z * radius);

            float speed = MathF.Max(0.02f, Speed + random.Signed * SpeedVariance);
            directions[i] = new float3(random.Signed * spread, speed, random.Signed * spread);
            lifetimes[i] = MathF.Max(0.05f, Lifetime + random.Signed * LifetimeVariance);
        }

        // skipped at identity so a system-space disc stays bit for bit the same
        var transform = Transform;
        if (transform != float4x4.Identity)
        {
            for (int i = 0; i < count; i++)
            {
                positions[i] = transform.MultiplyPoint(positions[i]);
                directions[i] = transform.MultiplyVector(directions[i]);
            }
        }
        return count;
    }
}
