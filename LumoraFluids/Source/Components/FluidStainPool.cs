// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core;

namespace Lumora.Fluids;

// lives on the worlds local fluid slot. decals on Forward+, surface quads on Mobile
// stains are coarse surface cells, a footprint adds to its cell, max 1024 per system
[ComponentCategory("Hidden")]
public sealed class FluidStainPool : ImplementableComponent
{
    public const int MaxStains = 1024;

    // m, one stain cell
    public const float CellSize = 0.1f;
}
