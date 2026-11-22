// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Lumora.Core.Math;

namespace Lumora.Core.Physics;

public enum ShapeBuildKind
{
    // triangle soup, every three points one face
    Mesh,
    // points the physics engine wraps a hull round
    Hull,
    // Width x Depth heights a unit apart, row by row
    Field,
}

// what a worker hands the physics engine, in body space at the build scale, ShapeBuildScale has the rest
public sealed class ShapeBuildData
{
    public ShapeBuildKind Kind;
    public float3[] Points = Array.Empty<float3>();
    public int Count;
    public float[] Heights = Array.Empty<float>();
    public int Width;
    public int Depth;
    // mesh faces collide from both sides
    public bool BackFaces;
    // false from a collider whose shape keeps changing, a cache file of it would never be read
    public bool Lasting = true;
    // whatever the collider needs back with the shape, a height field's placement say
    public object? Extra;
}
