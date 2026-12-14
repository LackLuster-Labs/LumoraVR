// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Runtime.CompilerServices;

namespace Lumora.Audio;

internal static class DspMath
{
    // add this and take it away again so anything under ~5e-26 rounds to exactly zero, audible values untouched
    // a decaying state never lands in subnormals where every op costs ~100x, fucking subnormals. no branch, no
    // compare in the hot loop -xlinka
    private const float FlushOffset = 1e-18f;

    public const float Ln10Over20 = 0.115129254f;
    public const float TwentyOverLn10 = 8.68588964f;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static float Flush(float value) => value + FlushOffset - FlushOffset;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static float DbToGain(float db) => MathF.Exp(db * Ln10Over20);

    public static double DbToGain(double db) => Math.Pow(10.0, db / 20.0);

    // clamp to range, NaN takes the fallback
    public static float Limit(float value, float min, float max, float fallback)
        => float.IsNaN(value) ? fallback : (value < min ? min : (value > max ? max : value));

    // per-sample one-pole coefficient, closes 1 - 1/e of a gap in the given seconds
    public static float OnePole(double seconds, double sampleRate)
        => seconds > 0.0 ? (float)(1.0 - Math.Exp(-1.0 / (seconds * sampleRate))) : 1f;

    // same, for a glide stepped once every `every` samples
    public static double OnePole(double seconds, double sampleRate, int every)
        => seconds > 0.0 ? 1.0 - Math.Exp(-every / (seconds * sampleRate)) : 1.0;

    // one-pole move that snaps, once a step changes nothing or leaves less than snap take the target
    // so a glide to 1 ends on bit-exact unity not a hair under
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static float Approach(float value, float target, float coefficient, float snap)
    {
        float next = value + (target - value) * coefficient;
        return next == value || MathF.Abs(target - next) < snap ? target : next;
    }

    // control-rate glide in the callers domain, octaves or dB. false once landed
    public static bool Glide(ref double value, double target, double coefficient, double tolerance)
    {
        double next = value + (target - value) * coefficient;
        if (next == value || Math.Abs(target - next) <= tolerance)
        {
            value = target;
            return false;
        }
        value = next;
        return true;
    }

    // tanh within 1e-4 everywhere, [7/6] Pade that hits exactly 1 at 4.97 and holds
    // a real tanh per oversampled sample costs more than the rest of a distortion stage combined, bloody expensive thing
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static float Tanh(float x)
    {
        if (x > 4.97f)
            return 1f;
        if (x < -4.97f)
            return -1f;
        float x2 = x * x;
        float numerator = x * (135135f + x2 * (17325f + x2 * (378f + x2)));
        float denominator = 135135f + x2 * (62370f + x2 * (3150f + x2 * 28f));
        return numerator / denominator;
    }

    public static float Peak(ReadOnlySpan<StereoSample> buffer)
    {
        float peak = 0f;
        for (int i = 0; i < buffer.Length; i++)
        {
            float amplitude = buffer[i].AbsoluteAmplitude;
            if (amplitude > peak)
                peak = amplitude;
        }
        return peak;
    }

    // mix laws. WetAndDry = 0 dry only, 0.5 both at full, 1 effect only, so an echo or room adds to the signal
    // crossfade is equal parts at 0.5 where a modulated copy cancels the dry deepest
    public static void WetAndDry(float mix, out float dry, out float wet)
    {
        dry = MathF.Min(1f, 2f * (1f - mix));
        wet = MathF.Min(1f, 2f * mix);
    }

    public static void Crossfade(float mix, out float dry, out float wet)
    {
        dry = 1f - mix;
        wet = mix;
    }

    public static int NextPowerOfTwo(int value)
    {
        int size = 1;
        while (size < value)
            size <<= 1;
        return size;
    }
}
