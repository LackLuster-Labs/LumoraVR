// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Runtime.InteropServices;

namespace Lumora.Core.Math;

[StructLayout(LayoutKind.Sequential)]
public struct float4x4 : IEquatable<float4x4>
{
    // column-major
    public float4 c0;
    public float4 c1;
    public float4 c2;
    public float4 c3;

    public static readonly float4x4 Identity = new float4x4(
        new float4(1, 0, 0, 0),
        new float4(0, 1, 0, 0),
        new float4(0, 0, 1, 0),
        new float4(0, 0, 0, 1)
    );

    public static readonly float4x4 Zero = new float4x4(
        float4.Zero,
        float4.Zero,
        float4.Zero,
        float4.Zero
    );

    public float4x4(float4 c0, float4 c1, float4 c2, float4 c3)
    {
        this.c0 = c0;
        this.c1 = c1;
        this.c2 = c2;
        this.c3 = c3;
    }

    // args column by column
    public float4x4(
        float m00, float m10, float m20, float m30,
        float m01, float m11, float m21, float m31,
        float m02, float m12, float m22, float m32,
        float m03, float m13, float m23, float m33)
    {
        c0 = new float4(m00, m10, m20, m30);
        c1 = new float4(m01, m11, m21, m31);
        c2 = new float4(m02, m12, m22, m32);
        c3 = new float4(m03, m13, m23, m33);
    }

    public float4 this[int column]
    {
        get
        {
            return column switch
            {
                0 => c0,
                1 => c1,
                2 => c2,
                3 => c3,
                _ => throw new IndexOutOfRangeException()
            };
        }
        set
        {
            switch (column)
            {
                case 0: c0 = value; break;
                case 1: c1 = value; break;
                case 2: c2 = value; break;
                case 3: c3 = value; break;
                default: throw new IndexOutOfRangeException();
            }
        }
    }

    public float this[int row, int column]
    {
        get => this[column][row];
        set
        {
            float4 col = this[column];
            col[row] = value;
            this[column] = col;
        }
    }

    public static float4x4 Translate(float3 translation)
    {
        return new float4x4(
            new float4(1, 0, 0, 0),
            new float4(0, 1, 0, 0),
            new float4(0, 0, 1, 0),
            new float4(translation.x, translation.y, translation.z, 1)
        );
    }

    public static float4x4 Scale(float3 scale)
    {
        return new float4x4(
            new float4(scale.x, 0, 0, 0),
            new float4(0, scale.y, 0, 0),
            new float4(0, 0, scale.z, 0),
            new float4(0, 0, 0, 1)
        );
    }

    public static float4x4 Scale(float scale)
    {
        return Scale(new float3(scale, scale, scale));
    }

    public static float4x4 Rotate(floatQ rotation)
    {
        float x = rotation.x;
        float y = rotation.y;
        float z = rotation.z;
        float w = rotation.w;

        float x2 = x + x;
        float y2 = y + y;
        float z2 = z + z;

        float xx = x * x2;
        float yy = y * y2;
        float zz = z * z2;
        float xy = x * y2;
        float xz = x * z2;
        float yz = y * z2;
        float wx = w * x2;
        float wy = w * y2;
        float wz = w * z2;

        return new float4x4(
            new float4(1 - (yy + zz), xy + wz, xz - wy, 0),
            new float4(xy - wz, 1 - (xx + zz), yz + wx, 0),
            new float4(xz + wy, yz - wx, 1 - (xx + yy), 0),
            new float4(0, 0, 0, 1)
        );
    }

    public static float4x4 TRS(float3 translation, floatQ rotation, float3 scale)
    {
        return Translate(translation) * Rotate(rotation) * Scale(scale);
    }

    // unrolled, an indexed loop does two switches per read and a column copy per write and every transform goes
    // through here. same sums in the same order, same bits out -xlinka
    public static float4x4 operator *(float4x4 a, float4x4 b)
    {
        return new float4x4(Column(a, b.c0), Column(a, b.c1), Column(a, b.c2), Column(a, b.c3));
    }

    private static float4 Column(in float4x4 a, in float4 b) => new float4(
        a.c0.x * b.x + a.c1.x * b.y + a.c2.x * b.z + a.c3.x * b.w,
        a.c0.y * b.x + a.c1.y * b.y + a.c2.y * b.z + a.c3.y * b.w,
        a.c0.z * b.x + a.c1.z * b.y + a.c2.z * b.z + a.c3.z * b.w,
        a.c0.w * b.x + a.c1.w * b.y + a.c2.w * b.z + a.c3.w * b.w);

    public static float4 operator *(float4x4 m, float4 v) => Column(m, v);

    // w = 1, result divided back by w
    public float3 MultiplyPoint(float3 point)
    {
        float4 v = this * new float4(point.x, point.y, point.z, 1);
        return new float3(v.x / v.w, v.y / v.w, v.z / v.w);
    }

    public float3 MultiplyPoint(in float3 point)
    {
        float4 v = this * new float4(point.x, point.y, point.z, 1);
        return new float3(v.x / v.w, v.y / v.w, v.z / v.w);
    }

    // w = 0, no translation
    public float3 MultiplyVector(float3 vector)
    {
        float4 v = this * new float4(vector.x, vector.y, vector.z, 0);
        return new float3(v.x, v.y, v.z);
    }

    public float3 MultiplyVector(in float3 vector)
    {
        float4 v = this * new float4(vector.x, vector.y, vector.z, 0);
        return new float3(v.x, v.y, v.z);
    }

    public float4x4 Transposed
    {
        get
        {
            return new float4x4(
                new float4(c0.x, c1.x, c2.x, c3.x),
                new float4(c0.y, c1.y, c2.y, c3.y),
                new float4(c0.z, c1.z, c2.z, c3.z),
                new float4(c0.w, c1.w, c2.w, c3.w)
            );
        }
    }

    public float Determinant
    {
        get
        {
            float a = c0.x, b = c1.x, c = c2.x, d = c3.x;
            float e = c0.y, f = c1.y, g = c2.y, h = c3.y;
            float i = c0.z, j = c1.z, k = c2.z, l = c3.z;
            float m = c0.w, n = c1.w, o = c2.w, p = c3.w;

            float kp_lo = k * p - l * o;
            float jp_ln = j * p - l * n;
            float jo_kn = j * o - k * n;
            float ip_lm = i * p - l * m;
            float io_km = i * o - k * m;
            float in_jm = i * n - j * m;

            return a * (f * kp_lo - g * jp_ln + h * jo_kn) -
                   b * (e * kp_lo - g * ip_lm + h * io_km) +
                   c * (e * jp_ln - f * ip_lm + h * in_jm) -
                   d * (e * jo_kn - f * io_km + g * in_jm);
        }
    }

    // affine only, assumes bottom row 0,0,0,1. singular gives identity
    public float4x4 Inverse
    {
        get
        {
            float m00 = c0.x, m01 = c1.x, m02 = c2.x;
            float m10 = c0.y, m11 = c1.y, m12 = c2.y;
            float m20 = c0.z, m21 = c1.z, m22 = c2.z;

            float det = m00 * (m11 * m22 - m12 * m21)
                      - m01 * (m10 * m22 - m12 * m20)
                      + m02 * (m10 * m21 - m11 * m20);

            // singular relative to the matrix size, a 0.0003 m/unit UI canvas has determinant 2.7e-11 and is still
            // invertible -xlinka
            float size = System.Math.Max(System.Math.Max(System.Math.Max(System.Math.Abs(m00), System.Math.Abs(m01)),
                    System.Math.Max(System.Math.Abs(m02), System.Math.Abs(m10))),
                System.Math.Max(System.Math.Max(System.Math.Abs(m11), System.Math.Abs(m12)),
                    System.Math.Max(System.Math.Max(System.Math.Abs(m20), System.Math.Abs(m21)), System.Math.Abs(m22))));
            if (size <= 0f || !float.IsFinite(det) || System.Math.Abs(det) <= 1e-7f * size * size * size)
                return Identity;

            float invDet = 1.0f / det;

            float i00 = (m11 * m22 - m12 * m21) * invDet;
            float i01 = (m02 * m21 - m01 * m22) * invDet;
            float i02 = (m01 * m12 - m02 * m11) * invDet;
            float i10 = (m12 * m20 - m10 * m22) * invDet;
            float i11 = (m00 * m22 - m02 * m20) * invDet;
            float i12 = (m02 * m10 - m00 * m12) * invDet;
            float i20 = (m10 * m21 - m11 * m20) * invDet;
            float i21 = (m01 * m20 - m00 * m21) * invDet;
            float i22 = (m00 * m11 - m01 * m10) * invDet;

            // -inv(R) * T
            float tx = c3.x, ty = c3.y, tz = c3.z;
            float i03 = -(i00 * tx + i01 * ty + i02 * tz);
            float i13 = -(i10 * tx + i11 * ty + i12 * tz);
            float i23 = -(i20 * tx + i21 * ty + i22 * tz);

            return new float4x4(
                new float4(i00, i10, i20, 0),
                new float4(i01, i11, i21, 0),
                new float4(i02, i12, i22, 0),
                new float4(i03, i13, i23, 1)
            );
        }
    }

    // full inverse, bottom row included (Inverse assumes affine). zero matrix when singular. built from the 2x2
    // minors of the top and bottom row pairs
    public float4x4 GeneralInverse
    {
        get
        {
            float a00 = c0.x, a01 = c1.x, a02 = c2.x, a03 = c3.x;
            float a10 = c0.y, a11 = c1.y, a12 = c2.y, a13 = c3.y;
            float a20 = c0.z, a21 = c1.z, a22 = c2.z, a23 = c3.z;
            float a30 = c0.w, a31 = c1.w, a32 = c2.w, a33 = c3.w;

            float s0 = a00 * a11 - a10 * a01;
            float s1 = a00 * a12 - a10 * a02;
            float s2 = a00 * a13 - a10 * a03;
            float s3 = a01 * a12 - a11 * a02;
            float s4 = a01 * a13 - a11 * a03;
            float s5 = a02 * a13 - a12 * a03;

            float t0 = a20 * a31 - a30 * a21;
            float t1 = a20 * a32 - a30 * a22;
            float t2 = a20 * a33 - a30 * a23;
            float t3 = a21 * a32 - a31 * a22;
            float t4 = a21 * a33 - a31 * a23;
            float t5 = a22 * a33 - a32 * a23;

            float det = s0 * t5 - s1 * t4 + s2 * t3 + s3 * t2 - s4 * t1 + s5 * t0;
            if (det == 0f || !float.IsFinite(det))
                return Zero;
            float inv = 1f / det;

            var result = new float4x4(
                new float4(
                    (a11 * t5 - a12 * t4 + a13 * t3) * inv,
                    (-a10 * t5 + a12 * t2 - a13 * t1) * inv,
                    (a10 * t4 - a11 * t2 + a13 * t0) * inv,
                    (-a10 * t3 + a11 * t1 - a12 * t0) * inv),
                new float4(
                    (-a01 * t5 + a02 * t4 - a03 * t3) * inv,
                    (a00 * t5 - a02 * t2 + a03 * t1) * inv,
                    (-a00 * t4 + a01 * t2 - a03 * t0) * inv,
                    (a00 * t3 - a01 * t1 + a02 * t0) * inv),
                new float4(
                    (a31 * s5 - a32 * s4 + a33 * s3) * inv,
                    (-a30 * s5 + a32 * s2 - a33 * s1) * inv,
                    (a30 * s4 - a31 * s2 + a33 * s0) * inv,
                    (-a30 * s3 + a31 * s1 - a32 * s0) * inv),
                new float4(
                    (-a21 * s5 + a22 * s4 - a23 * s3) * inv,
                    (a20 * s5 - a22 * s2 + a23 * s1) * inv,
                    (-a20 * s4 + a21 * s2 - a23 * s0) * inv,
                    (a20 * s3 - a21 * s1 + a22 * s0) * inv));
            return result.IsFinite ? result : Zero;
        }
    }

    // TRS(position, rotation, scale) gives the matrix back only without shear or projection
    public void Decompose(out float3 position, out floatQ rotation, out float3 scale)
    {
        position = c3.xyz;
        new float3x3(c0.xyz, c1.xyz, c2.xyz).Decompose(out rotation, out scale);
    }

    public bool IsFinite
        => float.IsFinite(c0.x) && float.IsFinite(c0.y) && float.IsFinite(c0.z) && float.IsFinite(c0.w)
            && float.IsFinite(c1.x) && float.IsFinite(c1.y) && float.IsFinite(c1.z) && float.IsFinite(c1.w)
            && float.IsFinite(c2.x) && float.IsFinite(c2.y) && float.IsFinite(c2.z) && float.IsFinite(c2.w)
            && float.IsFinite(c3.x) && float.IsFinite(c3.y) && float.IsFinite(c3.z) && float.IsFinite(c3.w);

    public static bool operator ==(float4x4 a, float4x4 b) =>
        a.c0 == b.c0 && a.c1 == b.c1 && a.c2 == b.c2 && a.c3 == b.c3;

    public static bool operator !=(float4x4 a, float4x4 b) => !(a == b);

    public bool Equals(float4x4 other) =>
        c0.Equals(other.c0) && c1.Equals(other.c1) && c2.Equals(other.c2) && c3.Equals(other.c3);

    public override bool Equals(object? obj) => obj is float4x4 other && Equals(other);

    public override int GetHashCode() => HashCode.Combine(c0, c1, c2, c3);

    public override string ToString() =>
        $"[{c0.x:F3}, {c1.x:F3}, {c2.x:F3}, {c3.x:F3}]\n" +
        $"[{c0.y:F3}, {c1.y:F3}, {c2.y:F3}, {c3.y:F3}]\n" +
        $"[{c0.z:F3}, {c1.z:F3}, {c2.z:F3}, {c3.z:F3}]\n" +
        $"[{c0.w:F3}, {c1.w:F3}, {c2.w:F3}, {c3.w:F3}]";
}
