// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Lumora.Core.Math;

namespace Lumora.Audio;

// no NaN from zero-length direction, shape or infinite MaxDistance, one in the mix kills a channel for the whole
// bloody session
// guards are written !(x > y) so a NaN input takes the safe branch -xlinka
internal static class Spatializer
{
    public const float SpeedOfSound = 343f;

    private const float PanEpsilon = 1e-5f;
    private const float BehindAttenuation = 0.85f;
    // -12 dB, far ear of a sound panned hard to one side
    private const float FarEarFloor = 0.25118864f;

    public static float ShapeGain(in AudioShape shape, float distance)
    {
        if (shape.Kind == AudioShapeKind.Global)
            return 1f;

        float min = MathF.Max(shape.MinDistance, 1e-4f);
        float max = shape.MaxDistance;
        if (!(distance > min))
            return 1f;

        switch (shape.Rolloff)
        {
            case AudioRolloffCurve.Logarithmic:
                return min / distance;

            case AudioRolloffCurve.LogarithmicFadeOff:
            {
                float gain = min / distance;
                if (float.IsPositiveInfinity(max))
                    return gain;
                if (distance >= max)
                    return 0f;
                float span = MathF.Max(max - min, 1e-4f);
                // 0.5 unit floor keeps tight shapes from snapping off
                // but it must never push the fade start inside MinDistance or the curve steps down at full volume
                float fade = MathF.Min(MathF.Max(0.1f * span, 0.5f), span);
                float fadeStart = max - fade;
                if (distance > fadeStart)
                    gain *= MathF.Max(0f, (max - distance) / fade);
                return gain;
            }

            default:
            {
                if (distance >= max)
                    return 0f;
                float span = MathF.Max(max - min, 1e-4f);
                return LuminaMath.Clamp(1f - (distance - min) / span, 0f, 1f);
            }
        }
    }

    public static void ChannelGains(in AudioOutputParams output, in AudioListenerParams listener, float3 delta, float distance, float shapeGain, out float left, out float right)
    {
        float flat = shapeGain * output.Volume;
        if (!float.IsFinite(flat))
            flat = 0f;

        if (!output.Spatialize || !(output.SpatialBlend > 0f) || output.Shape.Kind == AudioShapeKind.Global || !(distance > 0f))
        {
            left = flat;
            right = flat;
            return;
        }

        float3 local = listener.Rotation.Inverse * delta;
        float horizontal = MathF.Sqrt(local.x * local.x + local.z * local.z);
        float pan = LuminaMath.Clamp(local.x / (horizontal + PanEpsilon), -1f, 1f);
        // near ear and dead centre stay at full, only the far ear drops
        // straight ahead is as loud as unpositioned, hard to the side is never silent in one ear
        float panLeft = pan > 0f ? 1f + (FarEarFloor - 1f) * pan : 1f;
        float panRight = pan < 0f ? 1f - (FarEarFloor - 1f) * pan : 1f;
        // head faces -Z, so behind is positive local z
        if (local.z > 0f)
        {
            panLeft *= BehindAttenuation;
            panRight *= BehindAttenuation;
        }

        float range = MathF.Max(output.SpatializationTransitionRange, 1e-4f);
        float blend = LuminaMath.Clamp(output.SpatialBlend * SmoothStep((distance - output.SpatializationStartDistance) / range), 0f, 1f);

        left = (1f + (panLeft - 1f) * blend) * flat;
        right = (1f + (panRight - 1f) * blend) * flat;
        if (!float.IsFinite(left))
            left = 0f;
        if (!float.IsFinite(right))
            right = 0f;
    }

    // positioned share ChannelGains blends with, 0 when not positioned at all
    // the routed mix uses the same rule so stereo and surround agree on when a sound starts being positioned
    public static float PositionedShare(in AudioOutputParams output, float distance)
    {
        if (!output.Spatialize || !(output.SpatialBlend > 0f) || output.Shape.Kind == AudioShapeKind.Global || !(distance > 0f))
            return 0f;
        float range = MathF.Max(output.SpatializationTransitionRange, 1e-4f);
        return LuminaMath.Clamp(output.SpatialBlend * SmoothStep((distance - output.SpatializationStartDistance) / range), 0f, 1f);
    }

    // ChannelGains' ear gains at full position, direction in listener space
    public static void StereoPan(float3 local, out float left, out float right)
    {
        float horizontal = MathF.Sqrt(local.x * local.x + local.z * local.z);
        float pan = LuminaMath.Clamp(local.x / (horizontal + PanEpsilon), -1f, 1f);
        left = pan > 0f ? 1f + (FarEarFloor - 1f) * pan : 1f;
        right = pan < 0f ? 1f - (FarEarFloor - 1f) * pan : 1f;
        if (local.z > 0f)
        {
            left *= BehindAttenuation;
            right *= BehindAttenuation;
        }
    }

    public static float SmoothStep(float t)
    {
        if (!(t > 0f))
            return 0f;
        if (t >= 1f)
            return 1f;
        return t * t * (3f - 2f * t);
    }

    public static float Doppler(in AudioOutputParams output, in AudioListenerParams listener, float3 delta, float distance)
    {
        if (output.DopplerLevel == 0f || !(distance > 1e-4f))
            return 1f;
        float3 relative = output.Velocity - listener.Velocity;
        float closing = -float3.Dot(relative, delta / distance);
        if (!float.IsFinite(closing))
            return 1f;
        return LuminaMath.Clamp(1f + output.DopplerLevel * (closing / SpeedOfSound), 0.5f, 2f);
    }

    public static void ApplyVolume(Span<StereoSample> buffer, float volume)
    {
        if (!float.IsFinite(volume))
            volume = 0f;
        for (int i = 0; i < buffer.Length; i++)
            buffer[i] = buffer[i].Multiply(volume);
    }

    // last guard before the device. the master limiter already holds -1 dBFS, this is for when it doesn't
    public static void ClampFullScale(Span<StereoSample> buffer)
    {
        for (int i = 0; i < buffer.Length; i++)
        {
            StereoSample sample = buffer[i];
            buffer[i] = new StereoSample(ClampFullScale(sample.left), ClampFullScale(sample.right));
        }
    }

    private static float ClampFullScale(float sample)
    {
        if (sample > 1f)
            return 1f;
        if (sample < -1f)
            return -1f;
        return float.IsNaN(sample) ? 0f : sample;
    }
}
