// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Lumora.Core.Math;

namespace Lumora.Godot.Hooks.Particles;

// align_mode in EngineParticleRenderer.gdshaderinc
public static class ParticleAlignCode
{
    public const int Basis = 0;
    public const int FaceView = 1;
    public const int FaceCamera = 2;
    public const int Velocity = 3;
    public const int Axis = 4;
}

// world space. head centre in VR, the shader faces quads by the main camera so both eyes see one shape
public struct ParticleView
{
    public bool Valid;
    public float3 Position;
    public float3 Right;
    public float3 Up;
    public float3 Back;

    public static ParticleView Looking(in float3 position, in float3 right, in float3 up, in float3 back)
        => new ParticleView { Valid = true, Position = position, Right = right, Up = up, Back = back };

    public static readonly ParticleView None = new()
    {
        Valid = false,
        Right = new float3(1f, 0f, 0f),
        Up = new float3(0f, 1f, 0f),
        Back = new float3(0f, 0f, 1f),
    };
}

// system slot to world, columns carry the scale
public struct ParticleDrawSpace
{
    public float3 X;
    public float3 Y;
    public float3 Z;
    public float3 Origin;

    private float3 _ix;
    private float3 _iy;
    private float3 _iz;

    public bool Invertible { get; private set; }

    // largest axis scale over the smallest, how far a quad faced in world can reach past its size in system space
    public float Stretch { get; private set; }

    public static readonly ParticleDrawSpace Identity = From(new float3(1f, 0f, 0f), new float3(0f, 1f, 0f), new float3(0f, 0f, 1f), float3.Zero);

    public static ParticleDrawSpace From(in float4x4 m)
        => From(new float3(m.c0.x, m.c0.y, m.c0.z), new float3(m.c1.x, m.c1.y, m.c1.z), new float3(m.c2.x, m.c2.y, m.c2.z),
            new float3(m.c3.x, m.c3.y, m.c3.z));

    public static ParticleDrawSpace From(in float3 x, in float3 y, in float3 z, in float3 origin)
    {
        var space = new ParticleDrawSpace { X = x, Y = y, Z = z, Origin = origin };
        var yz = float3.Cross(y, z);
        var zx = float3.Cross(z, x);
        var xy = float3.Cross(x, y);
        float det = float3.Dot(x, yz);
        float lx = x.Length, ly = y.Length, lz = z.Length;
        float largest = MathF.Max(lx, MathF.Max(ly, lz));
        float smallest = MathF.Min(lx, MathF.Min(ly, lz));
        space.Invertible = float.IsFinite(det) && MathF.Abs(det) > 1e-9f * largest * largest * largest && largest > 0f;
        if (space.Invertible)
        {
            float inv = 1f / det;
            space._ix = yz * inv;
            space._iy = zx * inv;
            space._iz = xy * inv;
        }
        space.Stretch = smallest > 0f ? largest / smallest : 1f;
        return space;
    }

    public readonly float3 Point(in float3 p) => X * p.x + Y * p.y + Z * p.z + Origin;

    public readonly float3 Vector(in float3 v) => X * v.x + Y * v.y + Z * v.z;

    public readonly float3 InverseVector(in float3 w) => new(float3.Dot(_ix, w), float3.Dot(_iy, w), float3.Dot(_iz, w));

    public readonly float3 InversePoint(in float3 w) => InverseVector(w - Origin);
}

// Keep CPU quad facing identical to the shader for authored materials. - xlinka
public static class ParticleQuadMath
{
    private static readonly float3 WorldUp = new(0f, 1f, 0f);

    // m0/m1/center are MODEL_MATRIX columns, system space times the packed instance. x/y carry the size, n is unit
    public static void Face(int code, in float3 m0, in float3 m1, in float3 center, float rollCos, float rollSin, float noDirection,
        in ParticleView view, out float3 x, out float3 y, out float3 n)
    {
        float width = m0.Length;
        int mode = code;
        if (mode == ParticleAlignCode.Velocity && noDirection > 0.5f)
            mode = ParticleAlignCode.FaceView;

        if (mode == ParticleAlignCode.FaceView || mode == ParticleAlignCode.FaceCamera)
        {
            float height = m1.Length;
            var bx = view.Right;
            var by = view.Up;
            n = view.Back;
            if (mode == ParticleAlignCode.FaceCamera)
            {
                var toCamera = view.Position - center;
                float distance = toCamera.Length;
                n = distance > 1e-6f ? toCamera / distance : view.Back;
                var side = float3.Cross(WorldUp, n);
                float sideLength = side.Length;
                if (sideLength < 1e-4f)
                {
                    side = view.Right - n * float3.Dot(view.Right, n);
                    sideLength = MathF.Max(side.Length, 1e-6f);
                }
                bx = side / sideLength;
                by = float3.Cross(n, bx);
            }
            x = (bx * rollCos + by * rollSin) * width;
            y = (by * rollCos - bx * rollSin) * height;
            return;
        }

        y = m1;
        var toEye = view.Position - center;
        var across = float3.Cross(y, toEye);
        float acrossLength = across.Length;
        if (acrossLength < 1e-6f)
        {
            across = float3.Cross(y, view.Back);
            acrossLength = across.Length;
        }
        if (acrossLength < 1e-6f)
        {
            across = view.Right;
            acrossLength = 1f;
        }
        var xDir = across / acrossLength;
        x = xDir * width;
        float yLength = y.Length;
        var yDir = yLength > 1e-10f ? y / yLength : view.Up;
        n = float3.Cross(xDir, yDir);
    }

    // twist about local +Z, the roll a 2D rotation initializer writes
    public static float Roll(in floatQ q)
    {
        Roll(in q, out float c, out float s);
        return MathF.Atan2(s, c);
    }

    // same roll as cos and sin, one square root a particle where an angle costs an atan2 here and a sin and cos per
    // corner on the GPU -xlinka
    public static void Roll(in floatQ q, out float cos, out float sin)
    {
        float xx = 1f - 2f * (q.y * q.y + q.z * q.z);
        float xy = 2f * (q.x * q.y + q.w * q.z);
        float length = MathF.Sqrt(xx * xx + xy * xy);
        if (length < 1e-6f)
        {
            cos = 1f;
            sin = 0f;
            return;
        }
        cos = xx / length;
        sin = xy / length;
    }
}
