// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;

namespace Lumora.Core.Assets;

// each flag is one #define in the generated lit surface body
[Flags]
public enum LitSurfaceFeatures
{
    None = 0,
    Rim = 1 << 0,
    Intersect = 1 << 1,
    VertexAlbedo = 1 << 2,
    VertexEmissive = 1 << 3,
    VertexReflectance = 1 << 4,
    // projects on three planes from position, ignores mesh UVs
    Triplanar = 1 << 5,
}
