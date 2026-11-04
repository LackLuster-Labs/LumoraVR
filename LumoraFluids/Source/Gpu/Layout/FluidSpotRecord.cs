// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Runtime.InteropServices;
using Lumora.Core.Math;

namespace Lumora.Fluids;

// NormalShape = octahedral normal 12 + 12 bits, x 0-11 y 12-23, flatten in 24-31 as 0..1 short axis over long
// Meta = wetness bits 0-7, cure bits 8-15, bit 24 set for a spot on the wearer's head
// std430, 32 B, FluidLayout.glsli declares the same bytes
[StructLayout(LayoutKind.Sequential, Pack = 4)]
public struct FluidSpotRecord
{
    public const int Size = 32;

    // m, bone space
    public float3 Local;
    // mL now, after drying
    public float VolumeMl;
    // residue bone index
    public uint Bone;
    // RGBA8
    public uint Tint;
    public uint NormalShape;
    public uint Meta;
}
