// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Runtime.InteropServices;
using Lumora.Core.Math;

namespace Lumora.Fluids;

// std430, 144 B, FluidLayout.glsli declares the same bytes. Body is FluidLayout.None for static colliders -xlinka
[StructLayout(LayoutKind.Sequential, Pack = 4)]
public struct FluidColliderRecord
{
    public const int Size = 144;

    public floatQ Rotation;
    public float3 Position;
    public float Scale;
    public floatQ LastRotation;
    public float3 LastPosition;
    public float LastScale;
    public float3 HalfExtents;
    public float Radius;
    public float Stickiness;
    public float Wetting;
    public float Friction;
    // L/s/m2
    public float Absorb;
    public uint Kind;
    public uint GridIndex;
    public uint Body;
    public uint Frame;
    public uint Flags;
    // anchor slot index for cells keyed to it
    public uint Owner;
    // share of the approach speed a contact gives back along its normal, 0..1
    public float Bounce;
    // stable collider identity for anchors, 0 = untracked fixture -xlinka
    public uint Reserved1;
    // compound shapes accumulate torque about the same world-space body centre -xlinka
    public float3 BodyCenter;
    public uint Reserved2;

    [global::System.Obsolete("Renamed Bounce.")]
    public uint Reserved0 { readonly get => global::System.BitConverter.SingleToUInt32Bits(Bounce); set => Bounce = global::System.BitConverter.UInt32BitsToSingle(value); }
}
