// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Numerics;

namespace Lumora.Audio;

// shortens a rings audio without changing pitch, the read jumps ahead one period of the wave and crossfades into it
// reading faster would raise the voice -xlinka
public static class PeriodSkip
{
    // Hz. the skip is one period in this range, covers a voice's fundamental
    private const int HighestPeriodHz = 400;
    private const int LowestPeriodHz = 66;
    private const int OverlapHz = 200;

    // a longer skip must match this much better to be worth dropping more
    private const float BetterBy = 0.02f;

    public static int ShortestSkip(int sampleRate) => sampleRate / HighestPeriodHz;

    // false if the ring can't spare a skip, nothing read. position must be inside the ring
    public static bool TryRead(CircularAudioBuffer<StereoSample> ring, Span<StereoSample> target, ref long position, int sampleRate, int mostSkip, out int read, out int skipped)
    {
        read = 0;
        skipped = 0;
        int shortest = ShortestSkip(sampleRate);
        int longestPeriod = sampleRate / LowestPeriodHz;
        int longest = Math.Min(longestPeriod, mostSkip);
        int overlap = Math.Min(sampleRate / OverlapHz, target.Length);
        if (longest < shortest || overlap <= 0)
            return false;
        // match over a whole period of the lowest pitch, any shorter and a low wave matches at every length
        if (ring.AvailableSamples(position) < longest + Math.Max(longestPeriod, target.Length))
            return false;

        skipped = FindSkip(ring, position, shortest, longest, longestPeriod);

        for (int i = 0; i < overlap; i++)
            target[i] = ring[position + i].LerpTo(ring[position + skipped + i], (i + 1) / (float)overlap);

        position += skipped + overlap;
        read = overlap + ring.Read(target.Slice(overlap), ref position);
        return true;
    }

    private static int FindSkip(CircularAudioBuffer<StereoSample> ring, long position, int shortest, int longest, int window)
    {
        int count = longest + window;
        int lags = longest - shortest + 1;
        Span<float> wave = count <= 4096 ? stackalloc float[count] : new float[count];
        Span<float> scores = lags <= 2048 ? stackalloc float[lags] : new float[lags];
        for (int i = 0; i < count; i++)
            wave[i] = ring[position + i].ToMono().value;

        ReadOnlySpan<float> here = wave.Slice(0, window);
        float energy = Dot(here, here);
        if (energy <= 1e-9f)
            return shortest;

        ReadOnlySpan<float> first = wave.Slice(shortest, window);
        float otherEnergy = Dot(first, first);
        float best = float.NegativeInfinity;
        for (int skip = shortest; skip <= longest; skip++)
        {
            float score = otherEnergy > 1e-9f ? Dot(here, wave.Slice(skip, window)) / MathF.Sqrt(energy * otherEnergy) : -1f;
            scores[skip - shortest] = score;
            if (score > best)
                best = score;
            if (skip < longest)
            {
                float leaving = wave[skip];
                float arriving = wave[skip + window];
                otherEnergy += arriving * arriving - leaving * leaving;
            }
        }

        // take the shortest peak about as good as the best, a multiple of the period only drops more
        float enough = best - BetterBy;
        for (int i = 0; i < lags; i++)
        {
            if (scores[i] < enough)
                continue;
            bool rising = i + 1 < lags && scores[i + 1] > scores[i];
            if (!rising)
                return shortest + i;
        }
        return longest;
    }

    private static float Dot(ReadOnlySpan<float> a, ReadOnlySpan<float> b)
    {
        int width = Vector<float>.Count;
        Vector<float> sum = Vector<float>.Zero;
        int i = 0;
        for (; i <= a.Length - width; i += width)
            sum += new Vector<float>(a.Slice(i, width)) * new Vector<float>(b.Slice(i, width));
        float total = Vector.Sum(sum);
        for (; i < a.Length; i++)
            total += a[i] * b[i];
        return total;
    }
}
