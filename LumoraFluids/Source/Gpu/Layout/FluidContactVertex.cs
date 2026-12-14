// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Runtime.InteropServices;
using Lumora.Core.Math;

namespace Lumora.Fluids;

// std430, 48 B, FluidLayout.glsli declares the same bytes. GPU-skinned with the drawn avatar's four weights
// BoneN low 16 bits are FLUID_CONTACT_BONE_MASK, per-wearer index with part bones first, bone list rebuilds every
// frame
// k = r - FLUID_SKIN_BONE_FIRST gives Bones[SkinBoneStart + k] of its FluidPersonRecord, only if k < SkinBoneCount
// Bone0 bits 16-23 are FLUID_CONTACT_PART_SHIFT, the vertex's FluidBodyParts index
[StructLayout(LayoutKind.Sequential, Pack = 4)]
public struct FluidContactVertex
{
    public const int Size = 48;

    // m, bind pose
    public float3 Position;
    // octahedral
    public uint Normal;
    public float4 Weights;
    // bone in the low 16 bits, body part in bits 16-23
    public uint Bone0;
    public uint Bone1;
    public uint Bone2;
    public uint Bone3;
}
