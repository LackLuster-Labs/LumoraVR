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

    // EARS
    // level alone only says left or right, and a mono voice with gaps in it barely says that, music got away with it
    // cos its loud and wide and never stops
    // so a positioned sound gets what a head does to it, the far ear hears it later and duller and anything behind
    // is a touch quieter and loses its top. a cheap sphere, not a measured head - xlinka

    // metres, an average adult head
    private const float HeadRadius = 0.0875f;
    // woodworth's sphere, 0.66 ms between the ears with the sound hard to one side
    public const float MaxInterauralSeconds = HeadRadius / SpeedOfSound * (MathF.PI * 0.5f + 1f);
    // Hz, far ear cutoff with the sound hard to one side, it opens up as the sound comes round to the middle
    private const float ShadowCutoff = 1600f;
    // -12 dB high shelf on a sound straight behind, the ear flaps shade the top
    // through the one-pole shelf that reads about -4 at 2 kHz, -7 at 4 kHz and -9 to -10 above, 1.5 or less up to 1 kHz
    private const float RearShelfGain = 0.2511886f;
    // -2 dB across the whole band on a sound straight behind
    // the shelf alone left a voice behind you 0.1 dB quieter than in front so on speakers front and back were the same
    private const float RearFloor = 0.7943282f;

    private const float PanEpsilon = 1e-5f;
    // -12 dB across the whole band, far ear of a sound hard to one side
    // the shadow takes more off the top on top of this so the level gap grows with pitch like a real head
    // -6 was too gentle, on speakers that gap alone only gets a voice a third of the way out to the side speaker
    private const float FarEarFloor = 0.2511886f;

    public static float ShapeGain(in AudioOutputParams output, float distance)
    {
        float gain = ShapeGain(output.Shape, distance);
        if (output.Shape.Kind == AudioShapeKind.Global)
            return gain;
        float exponent = output.AttenuationExponent;
        if (float.IsFinite(exponent) && exponent > 0f && exponent != 1f)
            gain = MathF.Pow(gain, exponent);
        float range = output.HearingDistance;
        if (float.IsFinite(range) && range > 0f)
            gain *= LuminaMath.Clamp((range - distance) / (range * 0.2f), 0f, 1f);
        return gain;
    }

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

    // ear gains and the cues on top, both faded in by the positioned share
    public static void ChannelGains(in AudioOutputParams output, in AudioListenerParams listener, float3 delta, float distance,
        float shapeGain, int sampleRate, out float left, out float right, out BinauralCues cues)
    {
        float flat = shapeGain * output.Volume;
        if (!float.IsFinite(flat))
            flat = 0f;

        float blend = PositionedShare(output, distance);
        if (!(blend > 0f))
        {
            left = flat;
            right = flat;
            cues = BinauralCues.None;
            return;
        }

        float3 local = listener.Rotation.Inverse * delta;
        StereoPan(local, out float panLeft, out float panRight, output.PanningStrength);
        Cues(local, blend, sampleRate, out cues, output.PanningStrength);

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
    // near ear and dead centre stay at full, the far ear drops in dB with the sine of the angle so a voice 30 off
    // centre already splits by half the full gap, and anything behind drops a little in both ears
    // straight ahead is as loud as unpositioned, hard to the side is never silent in one ear
    // the side share counts height too so a voice right overhead sits in the middle instead of flipping to
    // whichever side it leans
    // strength scales every dB of it, the voice directionality slider lands here and in Cues
    public static void StereoPan(float3 local, out float left, out float right, float strength = 1f)
    {
        float length = MathF.Sqrt(local.x * local.x + local.y * local.y + local.z * local.z);
        float pan = LuminaMath.Clamp(local.x / (length + PanEpsilon), -1f, 1f);
        float rear = LuminaMath.Clamp(local.z / (length + PanEpsilon), 0f, 1f);
        float scale = Strength(strength);
        float far = MathF.Pow(FarEarFloor, scale * MathF.Abs(pan));
        float back = rear > 0f ? MathF.Pow(RearFloor, scale * rear * (2f - rear)) : 1f;
        left = (pan > 0f ? far : 1f) * back;
        right = (pan < 0f ? far : 1f) * back;
    }

    // 0 or junk from a caller that never set it means the default head
    private static float Strength(float strength) => float.IsFinite(strength) && strength > 0f ? strength : 1f;

    // the cues at full position, each faded in by share the way the ear gains are
    // head faces -Z so +x is the right and behind is +z
    // strength deepens the shadow and the rear shelf with the ear gains, the delay is the head's own and stays put
    public static void Cues(float3 local, float share, int sampleRate, out BinauralCues cues, float strength = 1f)
    {
        cues = BinauralCues.None;
        float length = MathF.Sqrt(local.x * local.x + local.y * local.y + local.z * local.z);
        if (!(share > 0f) || !(length > 1e-6f) || sampleRate <= 0)
            return;
        if (share > 1f)
            share = 1f;
        float lateral = local.x / length;
        float rear = local.z / length;
        if (!float.IsFinite(lateral) || !float.IsFinite(rear))
            return;
        float scale = Strength(strength);

        float side = MathF.Min(MathF.Abs(lateral), 1f);
        if (side > 0f)
        {
            // woodworth, radius over c times angle plus its sine
            float delay = HeadRadius / SpeedOfSound * (MathF.Asin(side) + side) * sampleRate * share;
            // cutoff falls from wide open in the middle to ShadowCutoff hard to the side, lower with more strength
            float pole = MathF.Exp(-2f * MathF.PI * ShadowCutoff / (side * scale * sampleRate)) * share;
            if (lateral > 0f)
            {
                cues.DelayLeft = delay;
                cues.ShadowLeft = pole;
            }
            else
            {
                cues.DelayRight = delay;
                cues.ShadowRight = pole;
            }
        }
        if (rear > 0f)
        {
            // eased so the darkening is mostly there by 120, not only right at the back
            rear = MathF.Min(rear, 1f);
            cues.Rear = 1f + (MathF.Pow(RearShelfGain, scale * rear * (2f - rear)) - 1f) * share;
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
