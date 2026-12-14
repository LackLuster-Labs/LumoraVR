// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Lumora.Core.Math;

namespace Lumora.Core.Assets.Interop;

// mirror Z across meshes, slots and script boundaries so package +Z-forward agrees with tracked -Z-forward.
// correcting only pose drivers leaves HUDs and scripts using the native head/root frame backwards - xlinka
internal static class PackageHandedness
{
    public static readonly floatQ TrackingFrame = floatQ.Identity;

    public static float3 Point(in float3 v) => new float3(v.x, v.y, -v.z);

    // angular quantities like angular velocity, euler angles, torque are pseudovectors
    // a mirror flips the components IN the mirror plane not the one across it
    public static float3 Axial(in float3 v) => new float3(-v.x, -v.y, v.z);

    // rotation conjugated by the reflection, the vector part is axial
    public static floatQ Rotation(in floatQ q) => new floatQ(-q.x, -q.y, q.z, q.w);

    // M' = R M R, R = diag(1, 1, -1, 1), negate row 2 and column 2, (2,2) gets negated twice and stays
    // written on the columns, same result whichever way the matrix is stored
    public static float4x4 Matrix(in float4x4 m) => new float4x4(
        new float4(m.c0.x, m.c0.y, -m.c0.z, m.c0.w),
        new float4(m.c1.x, m.c1.y, -m.c1.z, m.c1.w),
        new float4(-m.c2.x, -m.c2.y, m.c2.z, -m.c2.w),
        new float4(m.c3.x, m.c3.y, -m.c3.z, m.c3.w));

    // package stores sizes, scales and colours in the same float3 shape as positions and directions, only the name
    // differs, ffs
    // a miss leaves one member mirrored
    private static readonly string[] AxialNames = { "Angular", "Euler", "Torque", "Spin" };

    private static readonly string[] PolarNames =
    {
        "Position", "Offset", "Direction", "Normal", "Velocity", "Axis", "Point", "Center", "Centre",
        "Force", "Gravity", "Anchor", "Pivot", "Origin", "Translation", "Delta",
    };

    private static readonly string[] NeverNames = { "Scale", "Size", "Extent", "Range", "Color", "Colour", "HSV" };

    public static float3 Member(string memberName, in float3 v)
    {
        if (memberName is "Up" or "SwingReference" or "TwistReference")
            return Point(v);
        if (Contains(memberName, NeverNames))
            return v;
        if (Contains(memberName, AxialNames))
            return Axial(v);
        if (Contains(memberName, PolarNames))
            return Point(v);
        return v;
    }

    private static bool Contains(string name, string[] needles)
    {
        for (int i = 0; i < needles.Length; i++)
        {
            if (name.IndexOf(needles[i], StringComparison.Ordinal) >= 0)
                return true;
        }
        return false;
    }
}
