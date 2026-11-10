// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Threading;

namespace Lumora.Audio;

// shared by every player. one kernel for step <= 1 with the cutoff at the clips Nyquist, then one per 1/16 step up to
// 4x
// cutoff lowered and taps widened by the step so the passband keeps its shape
// past 4x the kernel stops growing and the top folds a little. built on first use, never freed
internal static class ClipKernels
{
    public const int Phases = 256;
    public const int MaxTaps = 64;
    private const int Steps = 16;
    private const double MaxWiden = 4.0;
    private const double Beta = 5.0;

    private static readonly Kernel?[] Built = new Kernel?[(int)((MaxWiden - 1.0) * Steps) + 1];

    public sealed class Kernel
    {
        public Kernel(int taps, float[] table, bool exact)
        {
            Taps = taps;
            Table = table;
            Exact = exact;
        }

        public int Taps { get; }

        // (Phases + 1) rows of Taps, row p for a position p / Phases past a frame, last row for a whole frame on
        public float[] Table { get; }

        // a whole-frame position reads the frame itself
        public bool Exact { get; }
    }

    public static Kernel For(double step)
    {
        int bucket = step > 1.0 && double.IsFinite(step) ? (int)Math.Min(Built.Length - 1, Math.Ceiling((step - 1.0) * Steps)) : 0;
        return Built[bucket] ?? Build(bucket);
    }

    private static Kernel Build(int bucket)
    {
        double widen = 1.0 + bucket / (double)Steps;
        double cutoff = 1.0 / widen;
        int taps = Math.Min(MaxTaps, 8 * (int)Math.Ceiling(2.0 * widen));
        int half = taps / 2;
        var table = new float[(Phases + 1) * taps];
        double norm = BesselI0(Beta);
        for (int row = 0; row <= Phases; row++)
        {
            double fraction = row / (double)Phases;
            double sum = 0.0;
            for (int j = 0; j < taps; j++)
            {
                double t = j - (half - 1) - fraction;
                double x = t / half;
                double window = x * x >= 1.0 ? 0.0 : BesselI0(Beta * Math.Sqrt(1.0 - x * x)) / norm;
                double value = cutoff * Sinc(cutoff * t) * window;
                table[row * taps + j] = (float)value;
                sum += value;
            }
            // unity at DC in every phase, or the gain would ripple at the rate the phase turns
            for (int j = 0; j < taps; j++)
                table[row * taps + j] = (float)(table[row * taps + j] / sum);
        }
        bool exact = bucket == 0;
        if (exact)
        {
            // the sincs zeros only land on whole frames to within rounding, bloody floats, so the first and last rows
            // are just the frame itself
            Array.Clear(table, 0, taps);
            table[half - 1] = 1f;
            Array.Clear(table, Phases * taps, taps);
            table[Phases * taps + half] = 1f;
        }
        var kernel = new Kernel(taps, table, exact);
        return Interlocked.CompareExchange(ref Built[bucket], kernel, null) ?? kernel;
    }

    private static double Sinc(double x)
        => Math.Abs(x) < 1e-12 ? 1.0 : Math.Sin(Math.PI * x) / (Math.PI * x);

    private static double BesselI0(double x)
    {
        double sum = 1.0;
        double term = 1.0;
        double half = x / 2.0;
        for (int k = 1; k < 64; k++)
        {
            term *= half / k;
            double add = term * term;
            sum += add;
            if (add < sum * 1e-17)
                break;
        }
        return sum;
    }
}
