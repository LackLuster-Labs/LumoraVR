// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Godot;
using Lumora.Core.Math;

namespace Lumora.Godot.Extensions;

public static class MathExtensions
{

    public static Vector3 ToGodot(this float3 v)
    {
        return new Vector3(v.x, v.y, v.z);
    }

    public static float3 ToLumora(this Vector3 v)
    {
        return new float3(v.X, v.Y, v.Z);
    }

    public static Vector2 ToGodot(this float2 v)
    {
        return new Vector2(v.x, v.y);
    }

    public static float2 ToLumora(this Vector2 v)
    {
        return new float2(v.X, v.Y);
    }

    public static Quaternion ToGodot(this floatQ q)
    {
        return new Quaternion(q.x, q.y, q.z, q.w);
    }

    public static floatQ ToLumora(this Quaternion q)
    {
        return new floatQ(q.X, q.Y, q.Z, q.W);
    }

    public static Transform3D ToGodot(this float4x4 m)
    {
        // float4x4 is column-major (c0, c1, c2, c3), Godot Basis is also column-major
        var basis = new Basis(
            new Vector3(m.c0.x, m.c0.y, m.c0.z),
            new Vector3(m.c1.x, m.c1.y, m.c1.z),
            new Vector3(m.c2.x, m.c2.y, m.c2.z)
        );

        var origin = new Vector3(m.c3.x, m.c3.y, m.c3.z);

        return new Transform3D(basis, origin);
    }

    public static float4x4 ToLumora(this Transform3D t)
    {
        // float4x4 16-arg ctor is COLUMN-major, first 4 args = c0, godots Basis.X/Y/Z are COLUMNS, origin is c3 -xlinka
        var b = t.Basis;
        var o = t.Origin;

        return new float4x4(
            b.X.X, b.X.Y, b.X.Z, 0f,   // c0 = Godot column 0
            b.Y.X, b.Y.Y, b.Y.Z, 0f,   // c1 = Godot column 1
            b.Z.X, b.Z.Y, b.Z.Z, 0f,   // c2 = Godot column 2
            o.X,   o.Y,   o.Z,   1f    // c3 = translation
        );
    }

    public static Color ToGodot(this color c)
    {
        return new Color(c.r, c.g, c.b, c.a);
    }

    public static color ToLumora(this Color c)
    {
        return new color(c.R, c.G, c.B, c.A);
    }

    public static Vector4 ToGodot(this float4 v)
    {
        return new Vector4(v.x, v.y, v.z, v.w);
    }

    public static float4 ToLumora(this Vector4 v)
    {
        return new float4(v.X, v.Y, v.Z, v.W);
    }
}

