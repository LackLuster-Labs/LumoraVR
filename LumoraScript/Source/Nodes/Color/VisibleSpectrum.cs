// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Lumora.Core.Math;

namespace Lumora.Script;

// CIE 1931 2-degree observer fit: Wyman, Sloan and Shirley (2013); D65 matrix: IEC 61966-2-1. - xlinka
// Integrate Planck in log space every 5 nm over 360–830 nm. Clamp below 500 K to avoid the fit's inaccurate far-red tail. - xlinka
internal static class VisibleSpectrum
{
    private const double FirstNm = 360.0;
    private const double StepNm = 5.0;
    private const int Samples = 95;
    // Planck's second radiation constant hc/k, nm K
    private const double C2 = 1.438777e7;
    private const double ColdestKelvin = 500.0;
    // hotter looks the same, and it keeps hc/(nm k T) away from 0
    private const double HottestKelvin = 1e9;

    private static readonly double[] Nm = new double[Samples];
    private static readonly double[] LogScale = new double[Samples];
    private static readonly double[] R = new double[Samples];
    private static readonly double[] G = new double[Samples];
    private static readonly double[] B = new double[Samples];

    static VisibleSpectrum()
    {
        for (int i = 0; i < Samples; i++)
        {
            Nm[i] = FirstNm + i * StepNm;
            LogScale[i] = -5.0 * Math.Log(Nm[i]);
            Response(Nm[i], out R[i], out G[i], out B[i]);
        }
    }

    public static color Wavelength(float nm)
    {
        Response(nm, out double r, out double g, out double b);
        return new color(Unit(r), Unit(g), Unit(b), 1f);
    }

    public static color BlackBody(float kelvin)
    {
        if (!(kelvin > 0f))
            return color.Black;
        double t = Math.Clamp(kelvin, ColdestKelvin, HottestKelvin);

        Span<double> log = stackalloc double[Samples];
        double top = double.NegativeInfinity;
        for (int i = 0; i < Samples; i++)
        {
            double x = C2 / (Nm[i] * t);
            log[i] = LogScale[i] - (x < 30.0 ? Math.Log(Math.Exp(x) - 1.0) : x);
            top = Math.Max(top, log[i]);
        }

        double r = 0.0, g = 0.0, b = 0.0;
        for (int i = 0; i < Samples; i++)
        {
            double weight = Math.Exp(log[i] - top);
            r += weight * R[i];
            g += weight * G[i];
            b += weight * B[i];
        }
        double peak = Math.Max(r, Math.Max(g, b));
        return peak > 0.0 ? new color(Unit(r / peak), Unit(g / peak), Unit(b / peak), 1f) : color.Black;
    }

    private static void Response(double nm, out double r, out double g, out double b)
    {
        double x = 1.056 * Lobe(nm, 599.8, 37.9, 31.0) + 0.362 * Lobe(nm, 442.0, 16.0, 26.7)
            - 0.065 * Lobe(nm, 501.1, 20.4, 26.2);
        double y = 0.821 * Lobe(nm, 568.8, 46.9, 40.5) + 0.286 * Lobe(nm, 530.9, 16.3, 31.1);
        double z = 1.217 * Lobe(nm, 437.0, 11.8, 36.0) + 0.681 * Lobe(nm, 459.0, 26.0, 13.8);
        r = 3.2406 * x - 1.5372 * y - 0.4986 * z;
        g = -0.9689 * x + 1.8758 * y + 0.0415 * z;
        b = 0.0557 * x - 0.2040 * y + 1.0570 * z;
    }

    // bell with separate widths below and above its peak
    private static double Lobe(double nm, double peak, double widthBelow, double widthAbove)
    {
        double t = (nm - peak) / (nm < peak ? widthBelow : widthAbove);
        return Math.Exp(-0.5 * t * t);
    }

    private static float Unit(double value) => value > 0.0 ? (float)Math.Min(value, 1.0) : 0f;
}
