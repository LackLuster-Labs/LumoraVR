// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;

namespace Lumora.Script;

internal static class EaseMath
{
    public const double Overshoot = 1.70158d;
    public const double Amplitude = 1d;
    public const double Period = 0.3d;

    // leftover spring swing when time runs out, subtracted so the last swing ends on the line
    private const double Residue = 1d / 1024d;

    public static bool AtEnd(double time, out double end)
    {
        end = time >= 1d ? 1d : 0d;
        return !(time > 0d) || time >= 1d;
    }

    public static (double At, double Offset, double Scale) Place(double time, EaseDirection direction) => direction switch
    {
        EaseDirection.Out => (1d - time, 1d, -1d),
        EaseDirection.InOut => time < 0.5d ? (2d * time, 0d, 0.5d) : (2d - 2d * time, 1d, -0.5d),
        EaseDirection.OutIn => time < 0.5d ? (1d - 2d * time, 0.5d, -0.5d) : (2d * time - 1d, 0.5d, 0.5d),
        _ => (time, 0d, 1d),
    };

    // dips below 0 by overshoot first, then on to 1. overshoot 0 is the plain cubic
    public static double BackIn(double t, double overshoot) => t * t * ((overshoot + 1d) * t - overshoot);

    // spring settling on 1, overshoots and wobbles down. amplitude sizes the swings, min 1
    // period is one swing's share of the whole, Period when 0 or below
    public static double ElasticOut(double t, double amplitude, double period)
    {
        if (!(period > 0d))
            period = Period;
        amplitude = Math.Max(amplitude, 1d);
        double shift = period / (2d * Math.PI) * Math.Asin(1d / amplitude);
        double fade = (Math.Pow(2d, -10d * t) - Residue) / (1d - Residue);
        return amplitude * fade * Math.Sin((t - shift) * (2d * Math.PI) / period) + 1d;
    }

    // four parabola bounces, the last lands on 1
    public static double BounceOut(double t)
    {
        const double Scale = 7.5625d;
        const double Span = 2.75d;
        if (t < 1d / Span)
            return Scale * t * t;
        if (t < 2d / Span)
        {
            t -= 1.5d / Span;
            return Scale * t * t + 0.75d;
        }
        if (t < 2.5d / Span)
        {
            t -= 2.25d / Span;
            return Scale * t * t + 0.9375d;
        }
        t -= 2.625d / Span;
        return Scale * t * t + 0.984375d;
    }
}
