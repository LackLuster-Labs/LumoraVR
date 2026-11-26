// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Core.Assets;

// TangentDir = tangent handedness, the sign that flips the bitangent. UV0s to UV3s = the four UV sets
public enum MeshDebugData
{
    Position,
    Color,
    ColorAlpha,
    Normals,
    Tangents,
    TangentDir,
    Bitangents,
    UV0s,
    UV1s,
    UV2s,
    UV3s
}
