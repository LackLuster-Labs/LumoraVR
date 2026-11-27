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

internal static class EmitterDirectionOptions
{
    public static DirectionTransformMode ToSim(this EmitterDirectionScaling scaling) => scaling switch
    {
        EmitterDirectionScaling.Scaled => DirectionTransformMode.AsVector,
        EmitterDirectionScaling.KeepLength => DirectionTransformMode.AsDirectionWithOriginalMagnitude,
        EmitterDirectionScaling.SystemAxes => DirectionTransformMode.AsTargetSpaceVector,
        _ => DirectionTransformMode.AsUnitDirection,
    };

    public static SphereEmitterDirection ToSim(this SphereEmitDirection direction) => direction switch
    {
        SphereEmitDirection.OutwardByDistance => SphereEmitterDirection.RadialProportional,
        SphereEmitDirection.Fixed => SphereEmitterDirection.Forced,
        _ => SphereEmitterDirection.RadialUniform,
    };
}
