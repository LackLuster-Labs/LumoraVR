// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;

namespace Lumora.Audio;

// magnitudes scaled by window sum so a sine on a bin reads its amplitude
// powers scaled by window energy so bins sum to the frames mean square and a band is a share of power -xlinka
public sealed class SpectrumAnalyzer
{
    private readonly StftAnalyzer _stft;
    private readonly float[] _re;
    private readonly float[] _im;
    private readonly float[] _magnitudes;
    private readonly float[] _powers;
    private readonly float _magnitudeScale;
    private readonly float _powerScale;

    public SpectrumAnalyzer(int fftSize, int hop, int sampleRate, WindowShape window = WindowShape.Hann, float kaiserBeta = SpectralWindow.DefaultKaiserBeta)
    {
        if (sampleRate <= 0)
            throw new ArgumentOutOfRangeException(nameof(sampleRate));
        _stft = new StftAnalyzer(fftSize, hop, window, kaiserBeta, primed: false);
        FftSize = fftSize;
        Hop = hop;
        SampleRate = sampleRate;
        Window = window;
        int bins = _stft.BinCount;
        _re = new float[bins];
        _im = new float[bins];
        _magnitudes = new float[bins];
        _powers = new float[bins];
        double sum = 0.0;
        double squares = 0.0;
        foreach (float w in _stft.Window)
        {
            sum += w;
            squares += (double)w * w;
        }
        _magnitudeScale = (float)(1.0 / Math.Max(sum, 1e-30));
        _powerScale = (float)(1.0 / Math.Max(fftSize * squares, 1e-30));
    }

    public int FftSize { get; }

    public int Hop { get; }

    public int SampleRate { get; }

    public WindowShape Window { get; }

    public int BinCount => _magnitudes.Length;

    public float BinWidth => (float)SampleRate / FftSize;

    public long Frames { get; private set; }

    public ReadOnlySpan<float> Magnitudes => _magnitudes;

    public ReadOnlySpan<float> Powers => _powers;

    public float BinFrequency(int bin) => bin * (float)SampleRate / FftSize;

    public void Reset()
    {
        _stft.Reset();
        Array.Clear(_magnitudes);
        Array.Clear(_powers);
        Frames = 0;
    }

    // takes samples up to the next frame boundary, returns how many
    public int Write(ReadOnlySpan<float> samples) => _stft.Write(samples);

    public bool TryAnalyze()
    {
        if (!_stft.TryRead(_re, _im))
            return false;
        int bins = _magnitudes.Length;
        int nyquist = FftSize % 2 == 0 ? bins - 1 : -1;
        for (int k = 0; k < bins; k++)
        {
            float squared = _re[k] * _re[k] + _im[k] * _im[k];
            // one-sided, every bin except DC and Nyquist counts for itself and its mirror
            float fold = k == 0 || k == nyquist ? 1f : 2f;
            _magnitudes[k] = MathF.Sqrt(squared) * fold * _magnitudeScale;
            _powers[k] = squared * fold * _powerScale;
        }
        Frames++;
        return true;
    }

    // dB relative to a full-scale sine, floored
    public void CopyDecibels(Span<float> destination, float floor = -120f)
    {
        int n = Math.Min(destination.Length, _magnitudes.Length);
        for (int k = 0; k < n; k++)
        {
            float m = _magnitudes[k];
            destination[k] = m > 0f ? MathF.Max(floor, 20f * MathF.Log10(m)) : floor;
        }
    }
}
