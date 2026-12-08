// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Simulation.Particles.Modules;

namespace Lumora.Core.Components;

public enum ForceApply
{
    // pushes, velocity grows by the force times strength each step
    [OldName("Additive")]
    Add,

    // bends the path, the speed stays
    [OldName("MaintainSpeed")]
    Bend,

    // turns toward the force at a rate set by strength, the speed stays
    [OldName("AlterDirection")]
    Steer,

    [OldName("OverrideVelocity")]
    SetVelocity,

    // the force's direction at the current speed
    [OldName("OverrideDirection")]
    SetDirection,
}

public enum ForceFalloff
{
    // one over distance squared, the distance clamps keep it sane up close
    [OldName("InverseSquared")]
    InverseSquare,

    [OldName("InverseLinear")]
    Inverse,

    // grows with distance squared
    [OldName("Squared")]
    Square,

    // grows with distance
    Linear,

    // same pull everywhere inside the clamp range
    Constant,
}

public enum FlipbookFrames
{
    // every frame in reading order
    [OldName("WholeSheet")]
    AllFrames,

    // one row only, each row is its own sequence
    [OldName("SingleRow")]
    OneRow,

    // one frame per particle picked at birth, no animation
    [OldName("RandomTile")]
    RandomFrame,
}

public enum SpawnDirection
{
    // Direction as set, the parent ignored
    [OldName("Forced")]
    Fixed,

    // the way the parent was first sent
    [OldName("InitialDirection")]
    ParentStart,

    // Direction turned by the parent's current rotation
    [OldName("Orientation")]
    ParentFacing,

    // the way the parent is travelling now, unit length
    [OldName("VelocityDirection")]
    ParentHeading,

    // the parent's velocity, speed included
    [OldName("Velocity")]
    ParentVelocity,
}

internal static class ParticleModeOptions
{
    public static ForceBlend ToSim(this ForceApply apply) => apply switch
    {
        ForceApply.Bend => ForceBlend.Bend,
        ForceApply.Steer => ForceBlend.Steer,
        ForceApply.SetVelocity => ForceBlend.SetVelocity,
        ForceApply.SetDirection => ForceBlend.SetDirection,
        _ => ForceBlend.Add,
    };

    public static FalloffCurve ToSim(this ForceFalloff falloff) => falloff switch
    {
        ForceFalloff.Inverse => FalloffCurve.Inverse,
        ForceFalloff.Square => FalloffCurve.Square,
        ForceFalloff.Linear => FalloffCurve.Linear,
        ForceFalloff.Constant => FalloffCurve.Constant,
        _ => FalloffCurve.InverseSquare,
    };

    public static FlipbookLayout ToSim(this FlipbookFrames frames) => frames switch
    {
        FlipbookFrames.OneRow => FlipbookLayout.OneRow,
        FlipbookFrames.RandomFrame => FlipbookLayout.RandomFrame,
        _ => FlipbookLayout.AllFrames,
    };

    public static SpawnDirectionMode ToSim(this SpawnDirection direction) => direction switch
    {
        SpawnDirection.ParentStart => SpawnDirectionMode.ParentStart,
        SpawnDirection.ParentFacing => SpawnDirectionMode.ParentFacing,
        SpawnDirection.ParentHeading => SpawnDirectionMode.ParentHeading,
        SpawnDirection.ParentVelocity => SpawnDirectionMode.ParentVelocity,
        _ => SpawnDirectionMode.Fixed,
    };
}
