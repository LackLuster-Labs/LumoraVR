// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Lumora.Core.Math;

namespace Lumora.Simulation.Particles.Emitters;

public enum DirectionScale
{
    // full transform including scale, a scaled emitter emits proportionally faster
    Scaled,

    KeepLength,

    Unit,

    // already in simulation space, left alone
    SystemAxes,
}

public enum BoxShapeDirection
{
    Fixed,

    NearestFace,
}

public enum SphereShapeDirection
{
    // straight out from the centre, unit length
    Outward,

    // out from the centre, faster the further out it spawned
    OutwardByDistance,

    // one authored direction for every particle
    Fixed,
}

public enum ConeShapeDirection
{
    Fixed,

    // out along the cone's flare
    AlongFlare,
}

public enum CirclePlane
{
    XY,
    XZ,
    YZ,
}

public enum CircleShapeDirection
{
    Outward,
    OutwardByDistance,
    Fixed,

    // fixed direction, scaled by how far out it spawned
    FixedStrongerOut,

    // fixed direction, scaled by how far IN it spawned
    FixedStrongerIn,
}

public enum CylinderShapeDirection
{
    Fixed,

    // straight out from the axis, ignores height
    FromAxis,

    // out from the cylinder's centre, the caps splay
    FromCentre,
}

public enum CylinderCapShapeDirection
{
    Fixed,
    FromAxis,

    // along the cap's own normal
    Facing,
}

public enum LineShapeDirection
{
    // relative to the line's own axis
    FollowLine,

    Fixed,
}

public enum MeshEmitSource
{
    Vertices,
    Edges,
    Faces,
}

public enum MeshEmitDirection
{
    // one direction in mesh space for every particle
    LocalSpace,

    // +Z is along the normal
    TangentSpace,
}

public static class DirectionScaleMath
{
    public static float3 Transform(in float4x4 trs, in float3 direction, DirectionScale mode)
    {
        switch (mode)
        {
            case DirectionScale.Scaled:
                return trs.MultiplyVector(direction);
            case DirectionScale.KeepLength:
                {
                    float magnitude = direction.Length;
                    var rotated = trs.MultiplyVector(direction);
                    float len = rotated.Length;
                    return len > 1e-6f ? rotated * (magnitude / len) : rotated;
                }
            case DirectionScale.Unit:
                return trs.MultiplyVector(direction).Normalized;
            case DirectionScale.SystemAxes:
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
