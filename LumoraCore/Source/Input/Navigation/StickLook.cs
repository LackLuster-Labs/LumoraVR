// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Lumora.Core.Math;

namespace Lumora.Core.Input;

// radians this step in mouse axes, x right, y down. deadzone is upstream on the action and pad driver
// only yaw ramps, a pitch that sped up would overshoot the floor -xlinka
public sealed class StickLook
{
    public const float YawDegreesPerSecond = 160f;
    public const float PitchShare = 0.7f;
    public const float Exponent = 2f;
    public const float RimStart = 0.95f;
    public const float BoostDelay = 0.15f;
    public const float BoostRamp = 0.35f;
    public const float BoostYaw = 1.75f;

    // seconds, longer steps clamp to this so a hitch can't spin the view
    private const float MaxStep = 0.1f;

    private const float DegToRad = MathF.PI / 180f;

    private float _rimTime;
    // how much of the rim ramp is in, 0 to 1
    private float _boost;

    public float2 Delta { get; private set; }

    public float2 Step(float2 stick, float deltaTime, float speed, bool invertY)
    {
        float dt = System.Math.Clamp(deltaTime, 0f, MaxStep);
        float magnitude = stick.Length;
        if (!(magnitude > 1e-5f) || dt <= 0f || speed <= 0f)
        {
            _rimTime = 0f;
            _boost = 0f;
            Delta = float2.Zero;
            return Delta;
        }
        if (magnitude > 1f)
        {
            stick /= magnitude;
            magnitude = 1f;
        }

        if (magnitude >= RimStart)
            _rimTime += dt;
        else
            _rimTime = 0f;
        _boost = System.Math.Clamp((_rimTime - BoostDelay) / BoostRamp, 0f, 1f);

        float response = MathF.Pow(magnitude, Exponent);
        float2 direction = stick / magnitude;
        float yawRate = YawDegreesPerSecond * DegToRad * speed * (1f + (BoostYaw - 1f) * _boost);
        float pitchRate = YawDegreesPerSecond * PitchShare * DegToRad * speed;

        // stick up is +y and looks up, mouse up is -y
        float pitch = -direction.y * response * pitchRate * dt;
        Delta = new float2(direction.x * response * yawRate * dt, invertY ? -pitch : pitch);
        return Delta;
    }

    public void Reset()
    {
        _rimTime = 0f;
        _boost = 0f;
        Delta = float2.Zero;
    }
}
