// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.IO;
using System.Numerics;

namespace Lumora.Audio;

// one channel's residuals in ALAC's adaptive Golomb code. the parameter follows a running mean, near zero the next
// code counts a run of zeros instead
// a prefix of nine ones escapes to the value written whole
// the mean is 32 bit unsigned and wraps like the encoder's, so a loud stretch adapts exactly as it was coded -xlinka
internal static class AlacRice
{
    private const int MeanShift = 9;
    private const uint MeanOne = 1u << MeanShift;
    private const int RunShift = 2;
    private const int RunDenominator = MeanShift - RunShift - 1;
    private const uint RunOffset = 1u << (RunDenominator - 2);
    private const int RunBias = 24;
    private const int EscapePrefix = 9;
    private const int RunEscapeBits = 16;
    private const uint MeanCeiling = 0xFFFF;

    public static void Decode(ref ClipBits bits, Span<int> residuals, int count, uint historyMult, uint initialHistory, int riceLimit,
        int sampleBits)
    {
        uint mean = initialHistory;
        uint runMask = (1u << riceLimit) - 1;
        uint zero = 0;
        int c = 0;
        while (c < count)
        {
            if (bits.Left <= 0)
                throw new InvalidDataException("an ALAC channel ends before its samples do");
            int k = 31 - BitOperations.LeadingZeroCount((mean >> MeanShift) + 3);
            if (k > riceLimit)
                k = riceLimit;
            uint n = ReadValue(ref bits, (1u << k) - 1, k, sampleBits);
            uint coded = n + zero;
            int sign = -(int)(coded & 1);
            residuals[c++] = ((int)((coded + 1) >> 1) ^ sign) - sign;
            mean = historyMult * coded + mean - ((historyMult * mean) >> MeanShift);
            if (n > MeanCeiling)
                mean = MeanCeiling;
            zero = 0;
            if ((mean << RunShift) < MeanOne && c < count)
            {
                zero = 1;
                int kz = BitOperations.LeadingZeroCount(mean) - RunBias + (int)((mean + RunOffset) >> RunDenominator);
                uint run = ReadRun(ref bits, ((1u << kz) - 1) & runMask, kz);
                if (run > (uint)(count - c))
                    throw new InvalidDataException("an ALAC run of zeros goes past its packet");
                residuals.Slice(c, (int)run).Clear();
                c += (int)run;
                if (run >= 65535)
                    zero = 0;
                mean = 0;
            }
        }
    }

    // a residual, unary prefix of ones then k bits where the last one only counts for values of two and up
    private static uint ReadValue(ref ClipBits bits, uint m, int k, int sampleBits)
    {
        int prefix = BitOperations.LeadingZeroCount(~bits.Peek(32));
        if (prefix >= EscapePrefix)
        {
            bits.Skip(EscapePrefix);
            return sampleBits > 32 ? bits.Read(sampleBits - 32) << 31 << 1 | bits.Read(32) : bits.Read(sampleBits);
        }
        bits.Skip(prefix + 1);
        uint value = (uint)prefix;
        if (k == 1)
            return value;
        uint tail = bits.Peek(k);
        value *= m;
        if (tail >= 2)
        {
            value += tail - 1;
            bits.Skip(k);
        }
        else
        {
            bits.Skip(k - 1);
        }
        return value;
    }

    // a run of zeros, same code, escaping to sixteen bits
    private static uint ReadRun(ref ClipBits bits, uint m, int k)
    {
        int prefix = BitOperations.LeadingZeroCount(~bits.Peek(32));
        if (prefix >= EscapePrefix)
        {
            bits.Skip(EscapePrefix);
            return bits.Read(RunEscapeBits);
        }
        bits.Skip(prefix + 1);
        uint tail = bits.Peek(k);
        if (tail < 2)
        {
            bits.Skip(k - 1);
            return (uint)prefix * m;
        }
        bits.Skip(k);
        return (uint)prefix * m + tail - 1;
    }
}
