// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Runtime.CompilerServices;

namespace Lumora.Audio;

// ALAC adaptive linear prediction undone, each sample = residual + prediction from the samples before it, relative to
// the oldest of them
// after each sample the coefficients step toward a better prediction exactly like the encoder stepped them
// sums wrap in 32 bits and coefficients in 16 like the encoders, every sample cut back to the channel width -xlinka
internal static class AlacPredictor
{
    // the special order that only integrates, each sample is its residual plus the sample before it
    public const int FirstDifference = 31;

    public static void Restore(ReadOnlySpan<int> residuals, Span<int> output, int count, Span<short> coefs, int order, int sampleBits, int denShift)
    {
        if (count <= 0)
            return;
        int cut = 32 - sampleBits;
        output[0] = residuals[0];
        if (order == 0)
        {
            residuals.Slice(1, count - 1).CopyTo(output.Slice(1));
            return;
        }
        if (order == FirstDifference)
        {
            int previous = output[0];
            for (int j = 1; j < count; j++)
            {
                previous = (residuals[j] + previous) << cut >> cut;
                output[j] = previous;
            }
            return;
        }

        int warm = Math.Min(order, count - 1);
        for (int j = 1; j <= warm; j++)
            output[j] = (residuals[j] + output[j - 1]) << cut >> cut;

        int lag = order + 1;
        int half = 1 << (denShift - 1);
        for (int j = lag; j < count; j++)
        {
            int top = output[j - lag];
            int sum = 0;
            for (int k = 0; k < order; k++)
                sum += coefs[k] * (output[j - 1 - k] - top);

            int residual = residuals[j];
            int left = residual;
            output[j] = (residual + top + ((sum + half) >> denShift)) << cut >> cut;

            if (residual > 0)
            {
                for (int k = order - 1; k >= 0; k--)
                {
                    int step = top - output[j - 1 - k];
                    int sign = Sign(step);
                    coefs[k] = (short)(coefs[k] - sign);
                    left -= (order - k) * ((sign * step) >> denShift);
                    if (left <= 0)
                        break;
                }
            }
            else if (residual < 0)
            {
                for (int k = order - 1; k >= 0; k--)
                {
                    int step = top - output[j - 1 - k];
                    int sign = Sign(step);
                    coefs[k] = (short)(coefs[k] + sign);
                    left -= (order - k) * ((-sign * step) >> denShift);
                    if (left >= 0)
                        break;
                }
            }
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static int Sign(int value) => (value >> 31) | (int)((uint)-value >> 31);
}
