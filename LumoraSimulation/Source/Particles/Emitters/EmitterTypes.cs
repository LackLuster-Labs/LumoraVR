// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Lumora.Core.Math;

namespace Lumora.Simulation.Particles.Emitters;

public enum DirectionTransformMode
{
    // full transform including scale, a scaled emitter emits proportionally faster
    AsVector,

    AsDirectionWithOriginalMagnitude,

    AsUnitDirection,

    // already in simulation space, left alone
    AsTargetSpaceVector,
}

public enum BoxEmitterDirection
{
    Fixed,

    ClosestFaceNormal,
}

public enum SphereEmitterDirection
{
    // straight out from the centre, unit length
    RadialUniform,

    // out from the centre, faster the further out it spawned
    RadialProportional,

    // one authored direction for every particle
    Forced,
}

public enum ConeEmitterDirection
{
    Fixed,

    // out along the cone's flare
    RadialUniform,
}

public enum CircleEmitterAlignment
{
    XY,
    XZ,
    YZ,
}

public enum CircleEmitterDirection
{
    RadialUniform,
    RadialProportional,
    Fixed,

    // fixed direction, scaled by how far out it spawned
    FixedProportional,

    // fixed direction, scaled by how far IN it spawned
    FixedReversedProportional,
}

public enum CylinderEmitterDirection
{
    Fixed,

    // straight out from the axis, ignores height
    CircleUniform,

    // out from the cylinder's centre, the caps splay
    RadialUniform,
}

public enum CylinderEmitterCapsDirection
{
    Fixed,
    RadialUniform,

    // along the cap's own normal
    Facing,
}

public enum LineEmitterDirection
{
    // relative to the line's own axis
    LineAligned,

    Fixed,
}

public enum MeshEmissionSource
{
    Vertices,
    Edges,
    Faces,
}

public enum MeshEmitterDirection
{
    // one direction in mesh space for every particle
    LocalSpace,

    // +Z is along the normal
    TangentSpace,
}

public static class DirectionTransformHelper
{
    public static float3 Transform(in float4x4 trs, in float3 direction, DirectionTransformMode mode)
    {
        switch (mode)
        {
            case DirectionTransformMode.AsVector:
                return trs.MultiplyVector(direction);
            case DirectionTransformMode.AsDirectionWithOriginalMagnitude:
            {
                float magnitude = direction.Length;
                var rotated = trs.MultiplyVector(direction);
                float len = rotated.Length;
                return len > 1e-6f ? rotated * (magnitude / len) : rotated;
            }
            case DirectionTransformMode.AsUnitDirection:
                return trs.MultiplyVector(direction).Normalized;
            case DirectionTransformMode.AsTargetSpaceVector:
                return direction;
            default:
                return float3.Zero;
        }
    }

    // weight 1 early outs, a slerp keeps the original at the poles
    public static void ApplyRandomSpread(Span<float3> directions, SeededRandom random, float weight)
    {
        if (weight <= 0f)
            return;
        if (weight >= 1f)
        {
            for (int i = 0; i < directions.Length; i++)
                directions[i] = random.OnUnitSphere * directions[i].Length;
            return;
        }
        for (int i = 0; i < directions.Length; i++)
            directions[i] = ParticleMath.BlendDirection(directions[i], random.OnUnitSphere, weight);
    }
}
