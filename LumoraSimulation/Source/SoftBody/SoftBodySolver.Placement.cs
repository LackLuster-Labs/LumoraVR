// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Lumora.Core.Math;

namespace Lumora.Simulation.SoftBody;

// One peer owns the body pose; others simulate deformation locally. Shift Pos and Prev together to preserve velocity, which arrives separately. - xlinka
public sealed partial class SoftBodySolver
{
    public float3 Centre => _particles == null || _particles.Length == 0 ? float3.Zero : Centroid();

    // rest offset from the rest centre, in the world frame the body was built in
    public float3 RestOffset(int index) => _restOffsets![index];

    public float3 RestLocal(int index) => _particles![index].RestLocal;

    public bool IsPinned(int index) => _particles![index].Pinned;

    // shape matching goal rotation, build frame
    public floatQ ShapeTurn
    {
        get => _shapeRotation;
        set => _shapeRotation = Unit(value, _shapeRotation);
    }

    // best fit rotation of the rest shape onto the particles, warm started, build frame. ShapeTurn follows the clouds
    // spin and leans toward this, this is the raw fit
    public floatQ FitTurn(in floatQ from, in float3 centre)
    {
        var particles = _particles;
        var rest = _restOffsets;
        if (particles == null || rest == null)
            return from;
        float3 a0 = float3.Zero, a1 = float3.Zero, a2 = float3.Zero;
        for (int i = 0; i < particles.Length; i++)
        {
            var p = particles[i].Pos - centre;
            var q = rest[i];
            a0 += p * q.x;
            a1 += p * q.y;
            a2 += p * q.z;
        }
        if (a0.LengthSquared + a1.LengthSquared + a2.LengthSquared < 1e-12f)
            return from;

        var rot = from;
        for (int iter = 0; iter < 12; iter++)
        {
            var r0 = rot * float3.Right;
            var r1 = rot * float3.Up;
            var r2 = rot * float3.Forward;
            var omega = (float3.Cross(r0, a0) + float3.Cross(r1, a1) + float3.Cross(r2, a2))
                * (1f / (MathF.Abs(float3.Dot(r0, a0) + float3.Dot(r1, a1) + float3.Dot(r2, a2)) + 1e-9f));
            float angle = omega.Length;
            if (angle < 1e-5f || !float.IsFinite(angle))
                break;
            rot = floatQ.AxisAngleRad(omega / angle, angle) * rot;
        }
        return Unit(rot, from);
    }

    // rotates every free particle about the pivot and shifts it, Prev too. the goal rotation turns as well or shape
    // matching pulls the body back
    public void MoveRigid(in float3 pivot, in floatQ turn, in float3 shift)
    {
        var particles = _particles;
        if (particles == null)
            return;
        bool turns = MathF.Abs(turn.w) < 0.9999999f;
        for (int i = 0; i < particles.Length; i++)
        {
            if (particles[i].Pinned)
                continue;
            if (turns)
            {
                particles[i].Pos = pivot + turn * (particles[i].Pos - pivot) + shift;
                particles[i].Prev = pivot + turn * (particles[i].Prev - pivot) + shift;
            }
            else
            {
                particles[i].Pos += shift;
                particles[i].Prev += shift;
            }
        }
        if (turns)
            _shapeRotation = Unit(turn * _shapeRotation, _shapeRotation);
    }

    // adds linear velocity in m/s and angular in rad/s about the pivot to every free particle
    public void AddMotion(in float3 pivot, in float3 linear, in float3 angular)
    {
        var particles = _particles;
        if (particles == null || !_wasSimulating)
            return;
        float dt = MathF.Max(_lastDt, 1e-4f);
        for (int i = 0; i < particles.Length; i++)
        {
            if (particles[i].Pinned)
                continue;
            var v = linear + float3.Cross(angular, particles[i].Pos - pivot);
            particles[i].Prev -= v * dt;
        }
    }

    public void Shift(int index, in float3 delta)
    {
        ref var p = ref _particles![index];
        if (p.Pinned)
            return;
        p.Pos += delta;
        p.Prev += delta;
    }

    // place at a remote position with no speed, for a late joiner's body or one that fell asleep on another machine
    public void Place(int index, in float3 at)
    {
        ref var p = ref _particles![index];
        if (p.Pinned || !IsFinite(at))
            return;
        p.Pos = at;
        p.Prev = at;
    }

    // puts it to sleep as if it settled here
    public void Rest()
    {
        var particles = _particles;
        if (particles == null)
            return;
        for (int i = 0; i < particles.Length; i++)
            particles[i].Prev = particles[i].Pos;
        if (_slowSteps != null)
            Array.Fill(_slowSteps, (byte)SleepSteps);
        IsAwake = false;
        LastFastestSpeed = 0f;
    }

    private static floatQ Unit(in floatQ q, in floatQ fallback)
    {
        float len = MathF.Sqrt(q.x * q.x + q.y * q.y + q.z * q.z + q.w * q.w);
        return len > 1e-6f && float.IsFinite(len) ? new floatQ(q.x / len, q.y / len, q.z / len, q.w / len) : fallback;
    }
}
