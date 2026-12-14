// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Runtime.InteropServices;

namespace Lumora.Core.Math;

[StructLayout(LayoutKind.Sequential)]
public struct float3 : IEquatable<float3>
{
    public float x;
    public float y;
    public float z;

    public static readonly float3 Zero = new float3(0f, 0f, 0f);
    public static readonly float3 One = new float3(1f, 1f, 1f);

    public static readonly float3 Forward = new float3(0f, 0f, 1f);
    public static readonly float3 Backward = new float3(0f, 0f, -1f);
    public static readonly float3 Up = new float3(0f, 1f, 0f);
    public static readonly float3 Down = new float3(0f, -1f, 0f);
    public static readonly float3 Right = new float3(1f, 0f, 0f);
    public static readonly float3 Left = new float3(-1f, 0f, 0f);

    public float3(float x, float y, float z)
    {
        this.x = x;
        this.y = y;
        this.z = z;
    }

    public float3(float value)
    {
        x = y = z = value;
    }

    public float this[int index]
    {
        get
        {
            return index switch
            {
                0 => x,
                1 => y,
                2 => z,
                _ => throw new IndexOutOfRangeException()
            };
        }
        set
        {
            switch (index)
            {
                case 0: x = value; break;
                case 1: y = value; break;
                case 2: z = value; break;
                default: throw new IndexOutOfRangeException();
            }
        }
    }

    // past about 1e19 or under 1e-19 the squares leave float range and read as inf or 0, those go through double
    public float Length
    {
        get
        {
            float square = x * x + y * y + z * z;
            return square >= 1e-30f && square <= 1e30f ? MathF.Sqrt(square) : (float)System.Math.Sqrt((double)x * x + (double)y * y + (double)z * z);
        }
    }

    public float LengthSquared => x * x + y * y + z * z;

    public float3 Normalized
    {
        get
        {
            float len = Length;
            if (len > 0f)
                return new float3(x / len, y / len, z / len);
            return Zero;
        }
    }

    public void Normalize()
    {
        float len = Length;
        if (len > 0f)
        {
            x /= len;
            y /= len;
            z /= len;
        }
    }

    public static float Dot(float3 a, float3 b)
    {
        return a.x * b.x + a.y * b.y + a.z * b.z;
    }

    public static float3 Cross(float3 a, float3 b)
    {
        return new float3(
            a.y * b.z - a.z * b.y,
            a.z * b.x - a.x * b.z,
            a.x * b.y - a.y * b.x
        );
    }

    public static float Distance(float3 a, float3 b)
    {
        return (a - b).Length;
    }

    public static float DistanceSquared(float3 a, float3 b)
    {
        return (a - b).LengthSquared;
    }

    public static float3 Lerp(float3 a, float3 b, float t)
    {
        return a + (b - a) * t;
    }

    public static float3 Reflect(float3 vector, float3 normal)
    {
        return vector - 2f * Dot(vector, normal) * normal;
    }

    public static float3 Project(float3 vector, float3 onNormal)
    {
        float sqrMag = Dot(onNormal, onNormal);
        if (sqrMag < float.Epsilon)
            return Zero;
        return onNormal * Dot(vector, onNormal) / sqrMag;
    }

    // radians
    public static float Angle(float3 a, float3 b)
    {
        float denominator = MathF.Sqrt(a.LengthSquared * b.LengthSquared);
        if (denominator < float.Epsilon)
            return 0f;
        float dot = System.Math.Clamp(Dot(a, b) / denominator, -1f, 1f);
        return MathF.Acos(dot);
    }

    // maxAngle in radians -xlinka
    public static float3 LimitSwing(float3 from, float3 to, float maxAngle)
    {
        float lenSq = from.LengthSquared;
        if (lenSq < float.Epsilon || to.LengthSquared < float.Epsilon)
            return to;

        float angle = Angle(from, to);
        if (angle <= maxAngle)
            return from;

        float3 axis = Cross(to, from);
        if (axis.LengthSquared < 1e-12f)
            return from;   // exactly opposed, no unique plane so leave it where it is

        return floatQ.AxisAngleRad(axis.Normalized, maxAngle) * to.Normalized * MathF.Sqrt(lenSq);
    }

    public static float3 operator +(float3 a, float3 b) => new float3(a.x + b.x, a.y + b.y, a.z + b.z);
    public static float3 operator -(float3 a, float3 b) => new float3(a.x - b.x, a.y - b.y, a.z - b.z);
    public static float3 operator *(float3 a, float3 b) => new float3(a.x * b.x, a.y * b.y, a.z * b.z);
    public static float3 operator /(float3 a, float3 b) => new float3(a.x / b.x, a.y / b.y, a.z / b.z);
    public static float3 operator *(float3 a, float b) => new float3(a.x * b, a.y * b, a.z * b);
    public static float3 operator *(float a, float3 b) => new float3(a * b.x, a * b.y, a * b.z);
    public static float3 operator /(float3 a, float b) => new float3(a.x / b, a.y / b, a.z / b);
    public static float3 operator -(float3 a) => new float3(-a.x, -a.y, -a.z);

    public static bool operator ==(float3 a, float3 b) => a.x == b.x && a.y == b.y && a.z == b.z;
    public static bool operator !=(float3 a, float3 b) => !(a == b);

    public bool Equals(float3 other) => x == other.x && y == other.y && z == other.z;
    public override bool Equals(object? obj) => obj is float3 other && Equals(other);
    public override int GetHashCode() => HashCode.Combine(x, y, z);
    public override string ToString() => $"({x}, {y}, {z})";
}
