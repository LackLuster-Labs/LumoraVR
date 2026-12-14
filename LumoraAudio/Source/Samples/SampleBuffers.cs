// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace Lumora.Audio;

public static class SampleBuffers
{
    public static Span<float> AsFloats(this Span<WideSample> samples) => MemoryMarshal.Cast<WideSample, float>(samples);
    public static ReadOnlySpan<float> AsFloats(this ReadOnlySpan<WideSample> samples) => MemoryMarshal.Cast<WideSample, float>(samples);

    public static int Sanitize(Span<float> buffer)
    {
        int count = 0;
        for (int i = 0; i < buffer.Length; i++)
        {
            if (!float.IsFinite(buffer[i]))
            {
                buffer[i] = 0f;
                count++;
            }
        }
        return count;
    }

    // interleaved float PCM <-> typed sample views, no copies, caller owns the memory
    public static Span<StereoSample> AsStereo(this Span<float> interleaved) => MemoryMarshal.Cast<float, StereoSample>(interleaved);
    public static ReadOnlySpan<StereoSample> AsStereo(this ReadOnlySpan<float> interleaved) => MemoryMarshal.Cast<float, StereoSample>(interleaved);
    public static Span<float> AsFloats(this Span<StereoSample> samples) => MemoryMarshal.Cast<StereoSample, float>(samples);
    public static ReadOnlySpan<float> AsFloats(this ReadOnlySpan<StereoSample> samples) => MemoryMarshal.Cast<StereoSample, float>(samples);

    public static void Mix(Span<StereoSample> target, ReadOnlySpan<StereoSample> source, float gain)
    {
        int n = Math.Min(target.Length, source.Length);
        for (int i = 0; i < n; i++)
            target[i] = target[i].Add(source[i].Multiply(gain));
    }

    public static void Mix(Span<StereoSample> target, ReadOnlySpan<StereoSample> source, float leftGain, float rightGain)
    {
        int n = Math.Min(target.Length, source.Length);
        for (int i = 0; i < n; i++)
            target[i] = target[i].Add(source[i].Scale(leftGain, rightGain));
    }

    // gains ramp across the buffer so a per-frame change doesn't click
    public static void MixRamped(Span<StereoSample> target, ReadOnlySpan<StereoSample> source, float leftFrom, float leftTo, float rightFrom, float rightTo)
    {
        int n = Math.Min(target.Length, source.Length);
        if (n == 0) return;
        float inv = 1f / n;
        for (int i = 0; i < n; i++)
        {
            float t = i * inv;
            target[i] = target[i].Add(source[i].Scale(leftFrom + (leftTo - leftFrom) * t, rightFrom + (rightTo - rightFrom) * t));
        }
    }

    // NaN or inf samples become silence, returns how many
    // one NaN survives every add and multiply after it and fucks the whole device frame
    public static int Sanitize(Span<StereoSample> buffer)
    {
        int count = 0;
        for (int i = 0; i < buffer.Length; i++)
        {
            var s = buffer[i];
            bool badLeft = !float.IsFinite(s.left);
            bool badRight = !float.IsFinite(s.right);
            if (badLeft || badRight)
            {
                buffer[i] = new StereoSample(badLeft ? 0f : s.left, badRight ? 0f : s.right);
                count++;
            }
        }
        return count;
    }

    public static void Clip(Span<StereoSample> buffer, float maxAmplitude)
    {
        for (int i = 0; i < buffer.Length; i++)
        {
            var s = buffer[i];
            buffer[i] = new StereoSample(Math.Clamp(s.left, -maxAmplitude, maxAmplitude), Math.Clamp(s.right, -maxAmplitude, maxAmplitude));
        }
    }
}
