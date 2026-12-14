// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Core.Components;

public enum ParticleQuadAlignment
{
    // parallel to the view plane, rolled by the particle rotation
    FaceView,

    // turned toward the eye with world up kept up, so turning your head leaves it still
    FaceCamera,

    // stretched along the direction of travel, turned toward the eye around it
    Velocity,

    // stands on Axis and turns toward the eye around it
    Axis,

    // lies in the plane Axis points out of
    Flat,

    // the particle's own rotation, no facing at all
    Rotation,
}

public enum ParticleMeshAlignment
{
    Rotation,

    // mesh forward (+Z) along the direction of travel, then the particle rotation
    Velocity,

    // mesh forward (+Z) toward the eye, then the particle rotation
    FaceCamera,
}

public enum ParticleBlendMode
{
    Alpha,
    Additive,
    Multiply,

    // texture colour already carries its alpha, dark parts darken and bright parts add
    Premultiplied,

    Opaque,

    // opaque with holes where the alpha is under half
    Cutout,
}

public enum ParticleSortMode
{
    None,

    // farthest first, what alpha blending wants
    ByDistance,

    NewestOnTop,
    OldestOnTop,
}

public enum ParticleAxisSpace
{
    World,

    // the particle system's own slot
    System,
}

// what a point is drawn as when the renderer has no texture
public enum ParticlePointShape
{
    SoftDot,
    Disc,
    Square,
}

// drawn when the renderer has no texture
public enum ParticleQuadShape
{
    SoftDot,
    Disc,
    Ring,
    Spark,
    Square,
}
