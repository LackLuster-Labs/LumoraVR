// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Lumora.Core.Math;

namespace Lumora.Core.Components.Avatar.IK;

// only body ACCELERATION pushes the arm, a velocity force at steady speed pins both hands behind the bloody hips -xlinka
public struct HandMotion
{
    // shoulder flexion, radians, forward positive
    public float Swing;
    public float SwingVelocity;

    // inertial hand drift off its pose in arm frame, x out y up z forward, arm-reach units
    public float3 Offset;
    public float3 Velocity;

    public const float MaxSwing = 1.2f;
    public const float MaxOffset = 0.15f;

    public void Reset()
    {
        Swing = 0f;
        SwingVelocity = 0f;
        Offset = float3.Zero;
        Velocity = float3.Zero;
    }

    // targetSwing radians. damping ratio, 1 = no overshoot
    // frequency Hz, caller keeps it above the stride rate so the swing keeps its phase
    // accel m/s^2 in arm frame, out up forward. reach metres. restOffset arm-reach units, raised/out while airborne
    public void Step(float targetSwing, float frequency, float damping, in float3 accel, float reach,
        in float3 restOffset, float dt)
    {
        if (dt <= 0f || reach <= 1e-4f)
            return;
        // a spring stepped once at a hitchs 4 Hz fucking explodes, long frames go in pieces
        int steps = dt > 0.02f ? System.Math.Min(6, (int)MathF.Ceiling(dt / 0.02f)) : 1;
        float h = dt / steps;
        float omega = MathF.PI * 2f * MathF.Max(frequency, 0.2f);
        float zeta = MathF.Max(damping, 0.05f);
        float offsetOmega = omega * 0.8f;
        float pendulum = reach * 0.55f;

        for (int i = 0; i < steps; i++)
        {
            float swingAccel = omega * omega * (targetSwing - Swing) - 2f * zeta * omega * SwingVelocity
                - accel.z / pendulum;
            SwingVelocity += swingAccel * h;
            Swing += SwingVelocity * h;
            if (MathF.Abs(Swing) > MaxSwing)
            {
                Swing = MathF.CopySign(MaxSwing, Swing);
                if (SwingVelocity * Swing > 0f)
                    SwingVelocity = 0f;
            }

            float3 drift = (restOffset - Offset) * (offsetOmega * offsetOmega) - Velocity * (2f * zeta * offsetOmega)
                - new float3(accel.x, accel.y, 0f) / reach;
            Velocity += drift * h;
            Offset += Velocity * h;
            float distance = Offset.Length;
            if (distance > MaxOffset)
            {
                float3 n = Offset / distance;
                Offset = n * MaxOffset;
                float outward = float3.Dot(Velocity, n);
                if (outward > 0f)
                    Velocity -= n * outward;
            }
        }
    }
}
