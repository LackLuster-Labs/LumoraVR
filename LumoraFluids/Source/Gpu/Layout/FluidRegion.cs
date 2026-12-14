// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Runtime.InteropServices;

namespace Lumora.Fluids;

// MaxSpeedBits is atomicMax over the float bits of anchor-relative speeds, works because positive floats sort like
// their bits
// 4h sleep region. std430, 16 B, FluidLayout.glsli declares the same bytes
[StructLayout(LayoutKind.Sequential, Pack = 4)]
public struct FluidRegion
{
    public const int Size = 16;

    public uint Awake;
    public uint MaxSpeedBits;
    public uint Particles;
    public uint QuietFrames;
}
