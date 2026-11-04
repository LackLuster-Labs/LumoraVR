// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Runtime.InteropServices;

namespace Lumora.Core.Math;

[StructLayout(LayoutKind.Sequential)]
public struct float2 : IEquatable<float2>
{
    public float x;
    public float y;

    public float2(float x, float y)
    {
        this.x = x;
        this.y = y;
    }

    public float2(float value)
    {
        x = y = value;
    }

    public static readonly float2 Zero = new float2(0f, 0f);
    public static readonly float2 One = new float2(1f, 1f);
    public static readonly float2 Right = new float2(1f, 0f);
    public static readonly float2 Up = new float2(0f, 1f);

    // past about 1e19 or under 1e-19 the squares leave float range and read as inf or 0, those go through double
    public float Length
    {
        get
        {
            float square = x * x + y * y;
            return square >= 1e-30f && square <= 1e30f ? MathF.Sqrt(square) : (float)System.Math.Sqrt((double)x * x + (double)y * y);
        }
    }

    public float LengthSquared => x * x + y * y;

    public float2 Normalized
    {
        get
        {
            float length = Length;
            return length > float.Epsilon ? this / length : Zero;
        }
    }

    public static float Dot(float2 a, float2 b) => a.x * b.x + a.y * b.y;

    public static float Distance(float2 a, float2 b)
    {
        float dx = a.x - b.x;
        float dy = a.y - b.y;
        return MathF.Sqrt(dx * dx + dy * dy);
    }

    public static float2 Lerp(float2 a, float2 b, float t)
    {
        t = System.Math.Clamp(t, 0f, 1f);
        return new float2(
            a.x + (b.x - a.x) * t,
            a.y + (b.y - a.y) * t
        );
    }

    public static float2 Min(float2 a, float2 b)
    {
        return new float2(
            MathF.Min(a.x, b.x),
            MathF.Min(a.y, b.y)
        );
    }

    public static float2 Max(float2 a, float2 b)
    {
        return new float2(
            MathF.Max(a.x, b.x),
            MathF.Max(a.y, b.y)
        );
    }

    public static float2 operator +(float2 a, float2 b) => new float2(a.x + b.x, a.y + b.y);
    public static float2 operator -(float2 a, float2 b) => new float2(a.x - b.x, a.y - b.y);
    public static float2 operator *(float2 a, float2 b) => new float2(a.x * b.x, a.y * b.y);
    public static float2 operator /(float2 a, float2 b) => new float2(a.x / b.x, a.y / b.y);
    public static float2 operator *(float2 a, float b) => new float2(a.x * b, a.y * b);
    public static float2 operator /(float2 a, float b) => new float2(a.x / b, a.y / b);
    public static float2 operator -(float2 a) => new float2(-a.x, -a.y);

    public static bool operator ==(float2 a, float2 b) => a.x == b.x && a.y == b.y;
    public static bool operator !=(float2 a, float2 b) => !(a == b);

    public bool Equals(float2 other) => x == other.x && y == other.y;

    public override bool Equals(object? obj) => obj is float2 other && Equals(other);

    public override int GetHashCode() => HashCode.Combine(x, y);

    public override string ToString() => $"({x}, {y})";


}
