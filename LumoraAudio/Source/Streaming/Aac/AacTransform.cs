// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;

namespace Lumora.Audio;

// a scaled DCT-IV of n points through an n/2 point complex FFT, the core of the IMDCT
// y[m] = scale * sum x[k] cos(pi/n (m + 1/2)(k + 1/2))
// even and odd inputs pair up as x[2p] - i x[n-1-2p], twiddled by exp(i pi (p + 1/8) / n) before and after a positive
// exponent transform. the real part lands on y[2j], the imaginary one on y[n-1-2j]. not thread safe
internal sealed class AacTransform
{
    private readonly int _size;
    private readonly ComplexFft _fft;
    private readonly float[] _preCos;
    private readonly float[] _preSin;
    private readonly float[] _postCos;
    private readonly float[] _postSin;
    private readonly float[] _re;
    private readonly float[] _im;
    private readonly float[] _scratch;

    public AacTransform(int size, double scale)
    {
        _size = size;
        int half = size / 2;
        _fft = ComplexFft.Get(half);
        _preCos = new float[half];
        _preSin = new float[half];
        _postCos = new float[half];
        _postSin = new float[half];
        for (int p = 0; p < half; p++)
        {
            double angle = Math.PI * (p + 0.125) / size;
            _preCos[p] = (float)(scale * Math.Cos(angle));
            _preSin[p] = (float)(scale * Math.Sin(angle));
            _postCos[p] = (float)Math.Cos(angle);
            _postSin[p] = (float)Math.Sin(angle);
        }
        _re = new float[half];
        _im = new float[half];
        _scratch = new float[_fft.ScratchLength];
    }

    public void Run(ReadOnlySpan<float> input, Span<float> output)
    {
        int n = _size;
        int half = n / 2;
        var re = _re;
        var im = _im;
        var preCos = _preCos;
        var preSin = _preSin;
        for (int p = 0; p < half; p++)
        {
            float a = input[2 * p];
            float b = input[n - 1 - 2 * p];
            float c = preCos[p];
            float s = preSin[p];
            re[p] = a * c + b * s;
            im[p] = a * s - b * c;
        }
        _fft.Inverse(re, im, _scratch, false);
        var postCos = _postCos;
        var postSin = _postSin;
        for (int j = 0; j < half; j++)
        {
            float r = re[j];
            float i = im[j];
            float c = postCos[j];
            float s = postSin[j];
            output[2 * j] = r * c - i * s;
            output[n - 1 - 2 * j] = r * s + i * c;
        }
    }
}
