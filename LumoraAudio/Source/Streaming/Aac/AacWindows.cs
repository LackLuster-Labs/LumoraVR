// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;

namespace Lumora.Audio;

// window shapes of ISO/IEC 14496-3 4.6.11.3.2 as rising halves, both symmetric so the falling half is the rising one
// backwards
// shape 0 = sine, shape 1 = KBD with alpha 4 for long windows and 6 for short. one set per frame length, shared by every decoder
internal sealed class AacWindows
{
    private static AacWindows? _frame1024;
    private static AacWindows? _frame960;

    private readonly float[] _longSine;
    private readonly float[] _longKbd;
    private readonly float[] _shortSine;
    private readonly float[] _shortKbd;

    private AacWindows(int frameLength)
    {
        int shortLength = frameLength / 8;
        _longSine = Sine(frameLength);
        _longKbd = Kbd(frameLength, 4.0);
        _shortSine = Sine(shortLength);
        _shortKbd = Kbd(shortLength, 6.0);
    }

    public float[] Long(int shape) => shape == 0 ? _longSine : _longKbd;

    public float[] Short(int shape) => shape == 0 ? _shortSine : _shortKbd;

    public static AacWindows For(int frameLength)
    {
        if (frameLength == 960)
            return _frame960 ??= new AacWindows(960);
        return _frame1024 ??= new AacWindows(1024);
    }

    // sin(pi (n + 1/2) / N) over the first half of an N = 2 half window
    private static float[] Sine(int half)
    {
        var window = new float[half];
        for (int n = 0; n < half; n++)
            window[n] = (float)Math.Sin(Math.PI * (n + 0.5) / (2 * half));
        return window;
    }

    // square root of the running sum of a Kaiser window of half + 1 points over its whole sum
    private static float[] Kbd(int half, double alpha)
    {
        var kaiser = new double[half + 1];
        double total = 0;
        double quarter = half / 2.0;
        for (int p = 0; p <= half; p++)
        {
            double r = (p - quarter) / quarter;
            kaiser[p] = BesselI0(Math.PI * alpha * Math.Sqrt(Math.Max(0.0, 1.0 - r * r)));
            total += kaiser[p];
        }
        var window = new float[half];
        double running = 0;
        for (int n = 0; n < half; n++)
        {
            running += kaiser[n];
            window[n] = (float)Math.Sqrt(running / total);
        }
        return window;
    }

    private static double BesselI0(double x)
    {
        double sum = 1.0;
        double term = 1.0;
        double half = x / 2.0;
        for (int k = 1; k < 200; k++)
        {
            double factor = half / k;
            term *= factor * factor;
            sum += term;
            if (term < sum * 1e-20)
                break;
        }
        return sum;
    }
}
