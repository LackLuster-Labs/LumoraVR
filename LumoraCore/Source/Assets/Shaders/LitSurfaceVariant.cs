// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Core.Assets;

public readonly record struct LitSurfaceVariant(
    string Body,
    bool Specular,
    BlendMode Blend,
    ZWrite ZWrite,
    ZTest ZTest,
    Culling Culling,
    bool DepthOffset,
    LitSurfaceFeatures Features);
