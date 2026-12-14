// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Lumora.Core.Math;

namespace Lumora.Core.Components;

// Motion uses a frame whose Y follows user up. The physics hook applies the resulting world movement.
public static class CharacterMotion
{
    public struct Step
    {
        public float3 Velocity;      // world, m/s, advanced on return
        public float3 Move;          // world, length is the requested pace
        public floatQ Frame;         // rotates world up onto the user's up
        public bool OnFloor;
        public bool Sliding;         // against ground too steep to walk, not too steep to stand against -xlinka
        public bool Weightless;
        public float Pull;           // m/s^2 against up, at the user's scale
        public float WalkSpeed;      // floor pace with crouch, sprint and surface in it
        public float StopSpeed;      // the pace braking on the floor is measured against
        public float AirSpeed;
        public float AirAcceleration;
        public float SlideSpeed;
        public float SlideAcceleration;
        public float JumpSpeed;      // off the floor, or off sliding ground when Sliding
        public float JumpBuffer;     // seconds a press still counts before touching down
        public bool JumpRequested;
        public float JumpAge;
        public float PlanarSpeed;    // speed along the floor before the move, comes back
    }

    public static void Advance(ref Step s, float delta)
    {
        floatQ back = s.Frame.Inverse;
        float3 v = back * s.Velocity;
        float3 move = back * s.Move;

        if (s.OnFloor)
        {
            // clamp downward velocity so it doesnt bounce
            if (v.y < 0f)
                v.y = 0f;
        }
        else
        {
            v.y -= s.Pull * delta;
        }

        // length = requested pace, well under one for a light stick push, anything above rest is input
        float pushed = move.x * move.x + move.y * move.y + move.z * move.z;
        bool hasInput = pushed > 1e-6f;

        if (s.OnFloor)
        {
            if (hasInput)
            {
                // instant traction, planar speed snaps to the target
                v.x = move.x * s.WalkSpeed;
                v.z = move.z * s.WalkSpeed;
            }
            else
            {
                float brake = s.StopSpeed * delta * 10f;
                v.x = Toward(v.x, 0f, brake);
                v.z = Toward(v.z, 0f, brake);
            }
        }
        else if (s.Weightless)
        {
            // nothing slows the body here, the stick steers any direction and letting go keeps the drift
            if (hasInput)
                v = Toward(v, move * s.AirSpeed, s.AirAcceleration * delta);
        }
        else if (hasInput)
        {
            // air control only adds toward the move direction, capped, so it steers without braking momentum
            // sliding steers the same way at its own pace, nothing holds the body so the slope still takes it -xlinka
            float length = MathF.Sqrt(move.x * move.x + move.z * move.z);
            float dirX = length > 0f ? move.x / length : 0f;
            float dirZ = length > 0f ? move.z / length : 0f;
            float along = v.x * dirX + v.z * dirZ;
            float pace = (s.Sliding ? s.SlideSpeed : s.AirSpeed) * MathF.Min(1f, length);
            if (along < pace)
            {
                float add = MathF.Min((s.Sliding ? s.SlideAcceleration : s.AirAcceleration) * delta, pace - along);
                v.x += dirX * add;
                v.z += dirZ * add;
            }
        }

        if (s.JumpRequested && s.OnFloor)
        {
            v.y = s.JumpSpeed;
            s.JumpRequested = false;
        }
        else if (s.JumpRequested && s.Sliding)
        {
            v.y = MathF.Max(v.y, s.JumpSpeed);
            s.JumpRequested = false;
        }
        else if (s.JumpRequested && (s.JumpAge += delta) > s.JumpBuffer)
        {
            s.JumpRequested = false;
        }

        s.PlanarSpeed = MathF.Sqrt(v.x * v.x + v.z * v.z);
        s.Velocity = s.Frame * v;
    }

    private static float Toward(float from, float to, float by)
        => MathF.Abs(to - from) <= by ? to : to > from ? from + by : from - by;

    private static float3 Toward(in float3 from, in float3 to, float by)
    {
        float3 gap = to - from;
        float length = gap.Length;
        return length <= by || length < 1e-9f ? to : from + gap / length * by;
    }

    // shortest rotation from one unit direction to another, exactly opposite rotates about oppositeAxis
    public static floatQ Swing(in float3 from, in float3 to, in float3 oppositeAxis)
    {
        float cos = System.Math.Clamp(float3.Dot(from, to), -1f, 1f);
        if (cos > 0.9999999f)
            return floatQ.Identity;
        float3 axis = float3.Cross(from, to);
        if (axis.LengthSquared < 1e-10f)
        {
            axis = oppositeAxis - from * float3.Dot(oppositeAxis, from);
            if (axis.LengthSquared < 1e-6f)
                axis = float3.Cross(from, MathF.Abs(from.x) < 0.9f ? float3.Right : float3.Forward);
        }
        return floatQ.AxisAngle(axis.Normalized, MathF.Acos(cos));
    }
}
