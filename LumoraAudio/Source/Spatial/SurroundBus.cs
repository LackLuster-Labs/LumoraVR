// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;

namespace Lumora.Audio;

// loops over interleaved channels a stride apart, gains as a rows x columns matrix
internal static class SurroundBus
{
    // input columns into output rows, each gain ramped old to new across the block so a moving sound glides between
    // speakers
    // a gain that stays at zero costs nothing
    public static void MixRamped(Span<float> into, int rows, ReadOnlySpan<float> input, int stride, int columns,
        ReadOnlySpan<float> from, ReadOnlySpan<float> to, int frame)
    {
        if (frame <= 0)
            return;
        float inverse = 1f / frame;
        for (int row = 0; row < rows; row++)
        {
            for (int column = 0; column < columns; column++)
            {
                int at = row * columns + column;
                float start = from[at];
                float end = to[at];
                if (start == 0f && end == 0f)
                    continue;
                int o = row;
                int s = column;
                if (start == end)
                {
                    for (int i = 0; i < frame; i++, o += rows, s += stride)
                        into[o] += input[s] * start;
                }
                else
                {
                    float step = (end - start) * inverse;
                    for (int i = 0; i < frame; i++, o += rows, s += stride)
                        into[o] += input[s] * (start + step * i);
                }
            }
        }
    }

    // a 2 x channels fold, onto stereo frames
    public static void Fold(ReadOnlySpan<float> input, int stride, int channels, ReadOnlySpan<float> fold, Span<StereoSample> into)
    {
        for (int i = 0, at = 0; i < into.Length; i++, at += stride)
        {
            float left = 0f;
            float right = 0f;
            for (int c = 0; c < channels; c++)
            {
                float s = input[at + c];
                left += s * fold[c];
                right += s * fold[channels + c];
            }
            into[i] = new StereoSample(left, right);
        }
    }

    // a lone channel goes through a stereo filter as itself twice and comes back as the mean of both sides
    public static void TakePair(ReadOnlySpan<float> input, int stride, int left, int right, Span<StereoSample> pair)
    {
        for (int i = 0, at = 0; i < pair.Length; i++, at += stride)
            pair[i] = new StereoSample(input[at + left], input[at + right]);
    }

    public static void PutPair(Span<float> output, int stride, int left, int right, ReadOnlySpan<StereoSample> pair)
    {
        if (left == right)
        {
            for (int i = 0, at = 0; i < pair.Length; i++, at += stride)
                output[at + left] = (pair[i].left + pair[i].right) * 0.5f;
            return;
        }
        for (int i = 0, at = 0; i < pair.Length; i++, at += stride)
        {
            output[at + left] = pair[i].left;
            output[at + right] = pair[i].right;
        }
    }
}
