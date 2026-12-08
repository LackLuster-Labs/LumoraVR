// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Simulation.Particles.Emitters;

namespace Lumora.Core.Components;

public enum EmitterDirectionScaling
{
    // turned by the emitter slot then made unit length, scaling the slot never speeds anything up
    Unit,

    // turned and stretched by the emitter slot, a bigger emitter fires faster
    Scaled,

    // turned by the emitter slot, keeps the length it was given
    KeepLength,

    // read in the systems own axes, the emitter slot never turns it
    SystemAxes,
}

public enum SphereEmitDirection
{
    // straight out from the centre, same speed wherever it spawned
    Outward,

    // straight out, faster the further from the centre it spawned
    OutwardByDistance,

    // every particle along Direction
    Fixed,
}

public enum CircleEmitDirection
{
    // straight out from the centre in the disc's plane, same speed wherever it spawned
    [OldName("RadialUniform")]
    Outward,

    // straight out, faster the further from the centre it spawned
    [OldName("RadialProportional")]
    OutwardByDistance,

    // every particle along Direction
    Fixed,

    // along Direction, faster toward the rim
    [OldName("FixedProportional")]
    FixedStrongerOut,

    // along Direction, faster toward the centre
    [OldName("FixedReversedProportional")]
    FixedStrongerIn,
}

public enum CylinderEmitDirection
{
    // every particle along Direction
    Fixed,

    // straight out from the axis, height ignored
    [OldName("CircleUniform")]
    FromAxis,

    // out from the middle of the cylinder, so the ends splay
    [OldName("RadialUniform")]
    FromCentre,
}

public enum CylinderCapDirection
{
    // every particle along Direction
    Fixed,

    // out from the axis across the cap
    [OldName("RadialUniform")]
    FromAxis,

    // along the cap's own normal
    Facing,
}

public enum LineEmitDirection
{
    // the end directions turn with the line
    [OldName("LineAligned")]
    FollowLine,

    // the end directions stay in the emitter's axes
    Fixed,
}

public enum ConeEmitDirection
{
    // every particle along Direction
    Fixed,

    // out along the cone's flare
    [OldName("RadialUniform")]
    AlongFlare,
}

internal static class EmitterDirectionOptions
{
    public static DirectionScale ToSim(this EmitterDirectionScaling scaling) => scaling switch
    {
        EmitterDirectionScaling.Scaled => DirectionScale.Scaled,
        EmitterDirectionScaling.KeepLength => DirectionScale.KeepLength,
        EmitterDirectionScaling.SystemAxes => DirectionScale.SystemAxes,
        _ => DirectionScale.Unit,
    };

    public static SphereShapeDirection ToSim(this SphereEmitDirection direction) => direction switch
    {
        SphereEmitDirection.OutwardByDistance => SphereShapeDirection.OutwardByDistance,
        SphereEmitDirection.Fixed => SphereShapeDirection.Fixed,
        _ => SphereShapeDirection.Outward,
    };

    public static CircleShapeDirection ToSim(this CircleEmitDirection direction) => direction switch
    {
        CircleEmitDirection.OutwardByDistance => CircleShapeDirection.OutwardByDistance,
        CircleEmitDirection.Fixed => CircleShapeDirection.Fixed,
        CircleEmitDirection.FixedStrongerOut => CircleShapeDirection.FixedStrongerOut,
        CircleEmitDirection.FixedStrongerIn => CircleShapeDirection.FixedStrongerIn,
        _ => CircleShapeDirection.Outward,
    };

    public static CylinderShapeDirection ToSim(this CylinderEmitDirection direction) => direction switch
    {
        CylinderEmitDirection.Fixed => CylinderShapeDirection.Fixed,
        CylinderEmitDirection.FromCentre => CylinderShapeDirection.FromCentre,
        _ => CylinderShapeDirection.FromAxis,
    };

    public static CylinderCapShapeDirection ToSim(this CylinderCapDirection direction) => direction switch
    {
        CylinderCapDirection.Fixed => CylinderCapShapeDirection.Fixed,
        CylinderCapDirection.FromAxis => CylinderCapShapeDirection.FromAxis,
        _ => CylinderCapShapeDirection.Facing,
    };

    public static LineShapeDirection ToSim(this LineEmitDirection direction)
        => direction == LineEmitDirection.Fixed ? LineShapeDirection.Fixed : LineShapeDirection.FollowLine;

    public static ConeShapeDirection ToSim(this ConeEmitDirection direction)
        => direction == ConeEmitDirection.Fixed ? ConeShapeDirection.Fixed : ConeShapeDirection.AlongFlare;
}
