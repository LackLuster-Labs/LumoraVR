// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;

namespace Lumora.Audio;

public enum ClipFadeCurve
{
    Linear,
    // sin/cos pair, a crossfade between unrelated material keeps its power through the middle
    EqualPower,
    // linear in dB over 60 dB, pulled to true silence at the quiet end
    Exponential,
}

public enum ClipTrimEnds
{
    Both,
    Start,
    End,
}

public static class ClipProcessing
{
    // bottom of the exponential fade, -60 dB
    // the curve is shifted by this and rescaled so it starts at true silence, not -60 dB
    private const double ExponentialFloor = 1e-3;

    public static double ToDecibels(double amplitude)
        => amplitude > 0.0 ? 20.0 * Math.Log10(amplitude) : double.NegativeInfinity;

    public static double FromDecibels(double decibels) => Math.Pow(10.0, decibels / 20.0);

    // LEVELS

    // NaN reads as silence
    public static float Peak(ReadOnlySpan<float> samples)
    {
        float peak = 0f;
        for (int i = 0; i < samples.Length; i++)
        {
            float magnitude = MathF.Abs(samples[i]);
            if (magnitude > peak)
                peak = magnitude;
        }
        return peak;
    }

    // all channels together, a full-scale sine reads -3.01 dBFS. non-finite counts as silence
    public static double Rms(ReadOnlySpan<float> samples)
    {
        if (samples.Length == 0)
            return 0.0;
        double sum = 0.0;
        for (int i = 0; i < samples.Length; i++)
        {
            double value = samples[i];
            if (double.IsFinite(value))
                sum += value * value;
        }
        return Math.Sqrt(sum / samples.Length);
    }

    // GAIN

    public static float[] Gain(ReadOnlySpan<float> samples, double decibels)
        => Scale(samples, FromDecibels(decibels));

    // a silent clip comes back unchanged, no gain reaches the target
    public static float[] NormalizePeak(ReadOnlySpan<float> samples, double targetDecibels)
    {
        float peak = Peak(samples);
        return Scale(samples, peak > 0f ? FromDecibels(targetDecibels) / peak : 1.0);
    }

    public static float[] NormalizeRms(ReadOnlySpan<float> samples, double targetDecibels)
    {
        double rms = Rms(samples);
        return Scale(samples, rms > 0.0 ? FromDecibels(targetDecibels) / rms : 1.0);
    }

    private static float[] Scale(ReadOnlySpan<float> samples, double gain)
    {
        var result = new float[samples.Length];
        for (int i = 0; i < samples.Length; i++)
            result[i] = (float)(samples[i] * gain);
        return result;
    }

    // TRIM

    public static float[] TrimSilence(ReadOnlySpan<float> samples, int channels, int sampleRate, double thresholdDecibels,
        double minimumSilenceSeconds, ClipTrimEnds ends, double padSeconds)
    {
        int frames = FrameCount(samples, channels);
        RequireRate(sampleRate);
        float threshold = (float)FromDecibels(thresholdDecibels);

        int soundStart = -1;
        for (int f = 0; f < frames; f++)
        {
            if (Reaches(samples, f, channels, threshold))
            {
                soundStart = f;
                break;
            }
        }
        if (soundStart < 0)
            return Array.Empty<float>();

        int soundEnd = soundStart;
        for (int f = frames - 1; f > soundStart; f--)
        {
            if (Reaches(samples, f, channels, threshold))
            {
                soundEnd = f;
                break;
            }
        }

        int minimum = ToFrames(minimumSilenceSeconds, sampleRate);
        int pad = ToFrames(padSeconds, sampleRate);
        int start = 0;
        int end = frames;
        if (ends != ClipTrimEnds.End && soundStart >= minimum)
            start = Math.Max(0, soundStart - pad);
        if (ends != ClipTrimEnds.Start && frames - 1 - soundEnd >= minimum)
            end = (int)Math.Min(frames, (long)soundEnd + 1 + pad);
        return Slice(samples, channels, start, end);
    }

    // seconds off each end, rounded to the nearest frame. cutting more than there is leaves nothing
    public static float[] Trim(ReadOnlySpan<float> samples, int channels, int sampleRate, double startSeconds, double endSeconds)
    {
        int frames = FrameCount(samples, channels);
        RequireRate(sampleRate);
        int start = Math.Min(frames, ToFrames(startSeconds, sampleRate));
        int end = Math.Max(start, frames - Math.Min(frames, ToFrames(endSeconds, sampleRate)));
        return Slice(samples, channels, start, end);
    }

    // FADES

    // fade-in gain at t, 0 at t = 0, 1 from t = 1 on. fade out is the same curve backwards
    public static double FadeGain(ClipFadeCurve curve, double t)
    {
        if (!(t > 0.0))
            return 0.0;
        if (t >= 1.0)
            return 1.0;
        return curve switch
        {
            ClipFadeCurve.Linear => t,
            ClipFadeCurve.EqualPower => Math.Sin(t * (Math.PI * 0.5)),
            _ => (Math.Pow(10.0, 3.0 * (t - 1.0)) - ExponentialFloor) / (1.0 - ExponentialFloor),
        };
    }

    // frame i of an n-frame fade gets FadeGain(i / n), so the first frame is silent and the one after the fade is
    // untouched
    // a fade longer than the clip covers the whole clip
    public static float[] FadeIn(ReadOnlySpan<float> samples, int channels, int sampleRate, double seconds, ClipFadeCurve curve)
    {
        int frames = FrameCount(samples, channels);
        RequireRate(sampleRate);
        int length = Math.Min(frames, ToFrames(seconds, sampleRate));
        var result = samples.ToArray();
        for (int f = 0; f < length; f++)
            ApplyGain(result, f, channels, FadeGain(curve, (double)f / length));
        return result;
    }

    // mirror of FadeIn, reverse then fade in then reverse back gives the same samples, so the last frame is silent
    public static float[] FadeOut(ReadOnlySpan<float> samples, int channels, int sampleRate, double seconds, ClipFadeCurve curve)
    {
        int frames = FrameCount(samples, channels);
        RequireRate(sampleRate);
        int length = Math.Min(frames, ToFrames(seconds, sampleRate));
        var result = samples.ToArray();
        int from = frames - length;
        for (int j = 0; j < length; j++)
            ApplyGain(result, from + j, channels, FadeGain(curve, (double)(length - 1 - j) / length));
        return result;
    }

    // LOOP

    public static float[] MakeLoopable(ReadOnlySpan<float> samples, int channels, int sampleRate, double crossfadeSeconds,
        ClipFadeCurve curve = ClipFadeCurve.EqualPower)
    {
        int frames = FrameCount(samples, channels);
        RequireRate(sampleRate);
        int overlap = Math.Min(frames / 2, ToFrames(crossfadeSeconds, sampleRate));
        if (overlap <= 0)
            return samples.ToArray();

        int length = frames - overlap;
        var result = new float[length * channels];
        samples.Slice(0, result.Length).CopyTo(result);
        for (int f = 0; f < overlap; f++)
        {
            double t = (double)f / overlap;
            double fadeIn = FadeGain(curve, t);
            double fadeOut = FadeGain(curve, 1.0 - t);
            int head = f * channels;
            int tail = (length + f) * channels;
            for (int c = 0; c < channels; c++)
                result[head + c] = (float)(samples[head + c] * fadeIn + samples[tail + c] * fadeOut);
        }
        return result;
    }

    // CHANNELS

    // average of every channel, one channel out
    public static float[] ToMono(ReadOnlySpan<float> samples, int channels)
    {
        int frames = FrameCount(samples, channels);
        var result = new float[frames];
        double scale = 1.0 / channels;
        for (int f = 0; f < frames; f++)
        {
            int at = f * channels;
            double sum = 0.0;
            for (int c = 0; c < channels; c++)
                sum += samples[at + c];
            result[f] = (float)(sum * scale);
        }
        return result;
    }

    // mid/side on channels 0 and 1, mid = (L + R) / 2 on both, sides = (L - R) / 2 on left and negated on right so
    // the two extractions add back to the original
    // channels past the pair stay with the mid. mono is all mid, no sides
    public static float[] ExtractMid(ReadOnlySpan<float> samples, int channels)
    {
        int frames = FrameCount(samples, channels);
        var result = samples.ToArray();
        if (channels < 2)
            return result;
        for (int f = 0; f < frames; f++)
        {
            int at = f * channels;
            float mid = (float)(((double)samples[at] + samples[at + 1]) * 0.5);
            result[at] = mid;
            result[at + 1] = mid;
        }
        return result;
    }

    public static float[] ExtractSides(ReadOnlySpan<float> samples, int channels)
    {
        int frames = FrameCount(samples, channels);
        var result = new float[samples.Length];
        if (channels < 2)
            return result;
        for (int f = 0; f < frames; f++)
        {
            int at = f * channels;
            float side = (float)(((double)samples[at] - samples[at + 1]) * 0.5);
            result[at] = side;
            result[at + 1] = -side;
        }
        return result;
    }

    // swaps L and R, anything past the front pair stays put
    public static float[] SwapChannels(ReadOnlySpan<float> samples, int channels)
    {
        int frames = FrameCount(samples, channels);
        var result = samples.ToArray();
        if (channels < 2)
            return result;
        for (int f = 0; f < frames; f++)
        {
            int at = f * channels;
            result[at] = samples[at + 1];
            result[at + 1] = samples[at];
        }
        return result;
    }

    public static float[] Reverse(ReadOnlySpan<float> samples, int channels)
    {
        int frames = FrameCount(samples, channels);
        var result = new float[samples.Length];
        for (int f = 0; f < frames; f++)
            samples.Slice(f * channels, channels).CopyTo(result.AsSpan((frames - 1 - f) * channels, channels));
        return result;
    }

    // HELPERS

    // rounded, never negative, NaN = 0
    public static int ToFrames(double seconds, int sampleRate)
    {
        if (!(seconds > 0.0))
            return 0;
        double frames = Math.Round(seconds * sampleRate);
        return frames >= int.MaxValue ? int.MaxValue : (int)frames;
    }

    internal static int FrameCount(ReadOnlySpan<float> samples, int channels)
    {
        if (channels <= 0)
            throw new ArgumentOutOfRangeException(nameof(channels), channels, "a clip needs at least one channel");
        if (samples.Length % channels != 0)
            throw new ArgumentException($"{samples.Length} samples is not a whole number of {channels}-channel frames", nameof(samples));
        return samples.Length / channels;
    }

    internal static void RequireRate(int sampleRate)
    {
        if (sampleRate <= 0)
            throw new ArgumentOutOfRangeException(nameof(sampleRate), sampleRate, "a sample rate must be positive");
    }

    private static bool Reaches(ReadOnlySpan<float> samples, int frame, int channels, float threshold)
    {
        int at = frame * channels;
        for (int c = 0; c < channels; c++)
        {
            if (MathF.Abs(samples[at + c]) >= threshold)
                return true;
        }
        return false;
    }

    private static void ApplyGain(float[] samples, int frame, int channels, double gain)
    {
        int at = frame * channels;
        for (int c = 0; c < channels; c++)
            samples[at + c] = (float)(samples[at + c] * gain);
    }

    private static float[] Slice(ReadOnlySpan<float> samples, int channels, int startFrame, int endFrame)
        => endFrame <= startFrame
            ? Array.Empty<float>()
            : samples.Slice(startFrame * channels, (endFrame - startFrame) * channels).ToArray();
}
