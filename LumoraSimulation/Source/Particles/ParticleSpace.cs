// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Lumora.Core.Math;

namespace Lumora.Simulation.Particles;

// System = live particles move with the systems slot. World = they stay where they spawned, whatever the system or
// its emitters do after -xlinka
public enum ParticleSpace
{
    System,
    World,
}

// maps live particles from one sim space to another without moving them in the world. sizes are never rebased, theyre
// in system units in both spaces
// a world frame only rescales so that case is a multiply and rotations are left alone -xlinka
public readonly struct ParticleRebase
{
    public readonly float4x4 Change;
    public readonly floatQ Turn;

    // a uniform scale about the origin and nothing else
    public readonly bool ScaleOnly;
    public readonly float Factor;

    public readonly bool Turns;

    public ParticleRebase(in float4x4 change)
    {
        Change = change;
        var c0 = change.c0;
        var c1 = change.c1;
        var c2 = change.c2;
        var c3 = change.c3;
        ScaleOnly = c0.y == 0f && c0.z == 0f && c1.x == 0f && c1.z == 0f && c2.x == 0f && c2.y == 0f
            && c3.x == 0f && c3.y == 0f && c3.z == 0f && c0.x == c1.y && c0.x == c2.z;
        Factor = c0.x;
        if (ScaleOnly)
        {
            Turn = floatQ.Identity;
            Turns = false;
        }
        else
        {
            change.Decompose(out _, out var turn, out _);
            Turn = turn.Normalized;
            Turns = Turn.x != 0f || Turn.y != 0f || Turn.z != 0f;
        }
    }

    // affine, no divide by w
    public float3 Point(in float3 p)
    {
        if (ScaleOnly)
            return p * Factor;
        var m = Change;
        return new float3(
            m.c0.x * p.x + m.c1.x * p.y + m.c2.x * p.z + m.c3.x,
            m.c0.y * p.x + m.c1.y * p.y + m.c2.y * p.z + m.c3.y,
            m.c0.z * p.x + m.c1.z * p.y + m.c2.z * p.z + m.c3.z);
    }

    public float3 Vector(in float3 v)
    {
        if (ScaleOnly)
            return v * Factor;
        var m = Change;
        return new float3(
            m.c0.x * v.x + m.c1.x * v.y + m.c2.x * v.z,
            m.c0.y * v.x + m.c1.y * v.y + m.c2.y * v.z,
            m.c0.z * v.x + m.c1.z * v.y + m.c2.z * v.z);
    }

    public floatQ Rotation(in floatQ rotation) => Turns ? (Turn * rotation).Normalized : rotation;

    public void Points(Span<float3> points)
    {
        if (ScaleOnly)
        {
            float f = Factor;
            for (int i = 0; i < points.Length; i++)
                points[i] *= f;
            return;
        }
        for (int i = 0; i < points.Length; i++)
            points[i] = Point(points[i]);
    }

    public void Vectors(Span<float3> vectors)
    {
        if (ScaleOnly)
        {
            float f = Factor;
            for (int i = 0; i < vectors.Length; i++)
                vectors[i] *= f;
            return;
        }
        for (int i = 0; i < vectors.Length; i++)
            vectors[i] = Vector(vectors[i]);
    }

    public void Rotations(Span<floatQ> rotations)
    {
        if (!Turns)
            return;
        var turn = Turn;
        for (int i = 0; i < rotations.Length; i++)
            rotations[i] = (turn * rotations[i]).Normalized;
    }
}
