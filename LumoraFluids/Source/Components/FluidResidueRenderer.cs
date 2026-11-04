// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core;

namespace Lumora.Fluids;

[ComponentCategory("Hidden")]
public sealed class FluidResidueRenderer : ImplementableComponent
{
    // spots drawn per avatar by tier, largest first when there are more
    public static int SpotsPerAvatar(FluidGpuTier tier) => tier switch
    {
        FluidGpuTier.Ultra or FluidGpuTier.High => 48,
        FluidGpuTier.Medium => 24,
        _ => 12,
    };

    // fine spot of 32 triangles from Medium up, light tiers and view-only machines draw 12
    public static bool FineSpots(FluidGpuTier tier) => tier >= FluidGpuTier.Medium;

    public const int MaxPeople = 16;
}
