// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;

namespace Lumora.Audio;

// synthesis filterbank of ISO/IEC 14496-3 4.6.11, IMDCT of a frame or its eight short windows, the window its
// sequence and shapes call for, then overlap-add with the previous frames half
// left slope takes the previous frames shape, the rest the current one
// output scaled to full scale 1.0, the standards samples are 16 bit sized. scratch only, the overlap lives with each
// channel. not thread safe
internal sealed class AacFilterbank
{
    public const int OnlyLong = 0;
    public const int LongStart = 1;
    public const int EightShort = 2;
    public const int LongStop = 3;

    private readonly int _long;
    private readonly int _short;
    private readonly int _flat;
    private readonly AacWindows _windows;
    private readonly AacTransform _longTransform;
    private readonly AacTransform _shortTransform;
    private readonly float[] _y;
    private readonly float[] _shortY;
    private readonly float[] _buffer;

    public AacFilterbank(int frameLength)
    {
        _long = frameLength;
        _short = frameLength / 8;
        _flat = (_long - _short) / 2;
        _windows = AacWindows.For(frameLength);
        // the standard's 2/N, then 16 bit full scale to 1.0
        _longTransform = new AacTransform(_long, 1.0 / (_long * 32768.0));
        _shortTransform = new AacTransform(_short, 1.0 / (_short * 32768.0));
        _y = new float[_long];
        _shortY = new float[_short];
        _buffer = new float[2 * _long];
    }

    // spectrum = frameLength values, short windows one after another. overlap = frameLength values, read and rewritten
    public void Run(ReadOnlySpan<float> spectrum, int sequence, int shape, int previousShape, Span<float> overlap, Span<float> output)
    {
        if (sequence == EightShort)
            RunShort(spectrum, shape, previousShape, overlap, output);
        else
            RunLong(spectrum, sequence, shape, previousShape, overlap, output);
    }

    private void RunLong(ReadOnlySpan<float> spectrum, int sequence, int shape, int previousShape, Span<float> overlap, Span<float> output)
    {
        int m = _long;
        int h = m / 2;
        var y = _y;
        _longTransform.Run(spectrum, y);

        // x[n] = y[h + n] for n < h, -y[3h - 1 - n] up to m
        if (sequence == LongStop)
        {
            var rise = _windows.Short(previousShape);
            int s = _short;
            int flat = _flat;
            for (int n = 0; n < flat; n++)
                output[n] = overlap[n];
            for (int n = flat; n < flat + s; n++)
                output[n] = overlap[n] + Unfold(y, n, h) * rise[n - flat];
            for (int n = flat + s; n < m; n++)
                output[n] = overlap[n] + Unfold(y, n, h);
        }
        else
        {
            var rise = _windows.Long(previousShape);
            for (int n = 0; n < h; n++)
                output[n] = overlap[n] + y[h + n] * rise[n];
            for (int n = h; n < m; n++)
                output[n] = overlap[n] - y[3 * h - 1 - n] * rise[n];
        }

        // x[m + n] = -y[h - 1 - n] for n < h, -y[n - h] up to m
        if (sequence == LongStart)
        {
            var fall = _windows.Short(shape);
            int s = _short;
            int flat = _flat;
            for (int n = 0; n < flat; n++)
                overlap[n] = Tail(y, n, h);
            for (int n = flat; n < flat + s; n++)
                overlap[n] = Tail(y, n, h) * fall[s - 1 - (n - flat)];
            for (int n = flat + s; n < m; n++)
                overlap[n] = 0f;
        }
        else
        {
            var fall = _windows.Long(shape);
            for (int n = 0; n < h; n++)
                overlap[n] = -y[h - 1 - n] * fall[m - 1 - n];
            for (int n = h; n < m; n++)
                overlap[n] = -y[n - h] * fall[m - 1 - n];
        }
    }

    private void RunShort(ReadOnlySpan<float> spectrum, int shape, int previousShape, Span<float> overlap, Span<float> output)
    {
        int m = _long;
        int s = _short;
        int hs = s / 2;
        var buffer = _buffer;
        Array.Clear(buffer);
        var y = _shortY;
        var fall = _windows.Short(shape);
        for (int w = 0; w < 8; w++)
        {
            _shortTransform.Run(spectrum.Slice(w * s, s), y);
            var rise = _windows.Short(w == 0 ? previousShape : shape);
            int at = _flat + w * s;
            for (int n = 0; n < hs; n++)
                buffer[at + n] += y[hs + n] * rise[n];
            for (int n = hs; n < s; n++)
                buffer[at + n] -= y[3 * hs - 1 - n] * rise[n];
            at += s;
            for (int n = 0; n < hs; n++)
                buffer[at + n] -= y[hs - 1 - n] * fall[s - 1 - n];
            for (int n = hs; n < s; n++)
                buffer[at + n] -= y[n - hs] * fall[s - 1 - n];
        }
        for (int n = 0; n < m; n++)
            output[n] = overlap[n] + buffer[n];
        for (int n = 0; n < m; n++)
            overlap[n] = buffer[m + n];
    }

    private static float Unfold(float[] y, int n, int h) => n < h ? y[h + n] : -y[3 * h - 1 - n];

    private static float Tail(float[] y, int n, int h) => n < h ? -y[h - 1 - n] : -y[n - h];
}
