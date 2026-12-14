// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Runtime.InteropServices;

namespace Lumora.Fluids;

// stored at both ends. Lambda accumulates across the substep's Jacobi pass and only the lower id writes it so f32,
// radius thins by microns a frame so f32 too
// StrainFlags = link strain as half float in the low 16, flags in the high 16
// 0x10000 chain = a strand link the surface draws as a tube, its FLUID_BOND_STRAND and FluidConstants.BondStrand but
// the surface calls it FLUID_BOND_CHAIN because of course it does
// 0x20000 elastocapillary = FLUID_BOND_ELASTO
// std430, 20 B, FluidLayout.glsli declares the same bytes
[StructLayout(LayoutKind.Sequential, Pack = 4)]
public struct FluidBond
{
    public const int Size = 20;

    // stable id, FluidLayout.None when empty
    public uint Partner;
    // m
    public float RestLength;
    // m
    public float Radius;
    public uint StrainFlags;
    public float Lambda;
}
