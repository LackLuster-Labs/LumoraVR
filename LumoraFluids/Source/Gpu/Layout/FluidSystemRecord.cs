// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Runtime.InteropServices;
using Lumora.Core.Math;

namespace Lumora.Fluids;

// zero half size = unbounded. Bounds and KillBelow are in the system frame's space, world space for frame 0
// std430, 64 B, FluidLayout.glsli declares the same bytes
[StructLayout(LayoutKind.Sequential, Pack = 4)]
public struct FluidSystemRecord
{
    public const int Size = 64;

    // m, in the system's frame
    public float3 BoundsCenter;
    public float Spacing;
    public float3 BoundsHalf;
    // m, y in the system's frame
    public float KillBelow;
    public uint Frame;
    public uint Flags;
    public uint SubstanceBase;
    public uint SubstanceCount;
    public float LedgerCell;
    public float SurfaceCell;
    public uint Capacity;
    public uint Reserved0;
}
