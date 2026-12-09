// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace Lumora.Audio;

// one output as one listener's ears hear it, the far ear late and dull and anything behind a touch darker
// a short line and two one-poles per ear, kept per output and listener so every ear hears its own head
// every cue ramps across the block like the gains do and the delay glides, so a sound walking round you or a fast
// head turn never clicks or zips - xlinka
internal sealed class BinauralEars
{
    // samples of delay per sample, a 2% pitch bend at most
    // a fast head turn moves the delay under 1% so this only ever holds back snap turns and teleports
    private const float MaxSlope = 0.02f;
    // where the rear shelf starts to bite in Hz, low enough that a voice's 2-4 kHz goes dull and not just the hiss
    private const float ShelfCorner = 1500f;

    private readonly float[] _left;
    private readonly float[] _right;
    private readonly int _mask;
    private readonly float _maxDelay;
    private readonly float _shelfPole;

    private int _write;
    private BinauralCues _at = BinauralCues.None;
    private bool _primed;
    private float _shadowLeft;
    private float _shadowRight;
    private float _shelfLeft;
    private float _shelfRight;

    public BinauralEars(int sampleRate)
    {
        int rate = sampleRate > 0 ? sampleRate : AudioSimulator.DefaultSampleRate;
        _maxDelay = MathF.Ceiling(Spatializer.MaxInterauralSeconds * rate) + 1f;
        int size = DspMath.NextPowerOfTwo((int)_maxDelay + 4);
        _left = new float[size];
        _right = new float[size];
        _mask = size - 1;
        _shelfPole = MathF.Exp(-2f * MathF.PI * ShelfCorner / rate);
    }

    // a new sound, the lines still hold the tail of the last one
    // silence is a true past, so cleared lines count as primed
    public void Clear()
    {
        _primed = true;
        Array.Clear(_left);
        Array.Clear(_right);
        _shadowLeft = 0f;
        _shadowRight = 0f;
        _shelfLeft = 0f;
        _shelfRight = 0f;
    }

    // back to how it was made, for the next listener to use
    public void Reset()
    {
        Clear();
        _at = BinauralCues.None;
        _primed = false;
        _write = 0;
    }

    // input through the ramped ear gains and the cues, added into the mix
    // fresh means the pair was silent last block, the cues land at once on cleared lines since the gains fade in
    // from nothing anyway
    public void Mix(ReadOnlySpan<StereoSample> input, Span<StereoSample> into, float leftFrom, float leftTo,
        float rightFrom, float rightTo, in BinauralCues target, bool fresh)
    {
        int n = Math.Min(input.Length, into.Length);
        if (n <= 0)
            return;

        if (fresh)
            Clear();

        BinauralCues to = target;
        to.DelayLeft = Math.Clamp(to.DelayLeft, 0f, _maxDelay);
        to.DelayRight = Math.Clamp(to.DelayRight, 0f, _maxDelay);
        if (fresh)
            _at = to;
        // made while the sound was already playing, the lines have no past to read yet
        // the delays wait one block for it, the rest starts now
        if (!_primed)
        {
            to.DelayLeft = 0f;
            to.DelayRight = 0f;
            _primed = true;
        }
        BinauralCues from = _at;
        float step = MaxSlope * n;
        to.DelayLeft = Toward(from.DelayLeft, to.DelayLeft, step);
        to.DelayRight = Toward(from.DelayRight, to.DelayRight, step);

        ReadOnlySpan<float> source = MemoryMarshal.Cast<StereoSample, float>(input.Slice(0, n));
        Span<float> mix = MemoryMarshal.Cast<StereoSample, float>(into.Slice(0, n));
        Ear(source, mix, 0, _left, ref _shadowLeft, ref _shelfLeft, leftFrom, leftTo, from.DelayLeft, to.DelayLeft,
            from.ShadowLeft, to.ShadowLeft, from.Rear, to.Rear, n);
        Ear(source, mix, 1, _right, ref _shadowRight, ref _shelfRight, rightFrom, rightTo, from.DelayRight, to.DelayRight,
            from.ShadowRight, to.ShadowRight, from.Rear, to.Rear, n);
        _write = (_write + n) & _mask;
        _at = to;
    }

    // one ear, interleaved stereo in and out, channel picks the side
    // the gain ramp is the same sum SampleBuffers.MixRamped does, so with no cues this is the plain mix to the bit
    private void Ear(ReadOnlySpan<float> source, Span<float> mix, int channel, float[] line, ref float shadow, ref float shelf,
        float gainFrom, float gainTo, float delayFrom, float delayTo, float poleFrom, float poleTo, float rearFrom,
        float rearTo, int n)
    {
        float inverse = 1f / n;
        float gainSpan = gainTo - gainFrom;
        float delaySpan = delayTo - delayFrom;
        float poleSpan = poleTo - poleFrom;
        float rearSpan = rearTo - rearFrom;
        bool delayed = delayFrom != 0f || delayTo != 0f;
        bool shaded = poleFrom != 0f || poleTo != 0f;
        bool darkened = rearFrom != 1f || rearTo != 1f;
        int mask = _mask;
        int write = _write;
        float c = _shelfPole;
        float s = shadow;
        float l = shelf;

        for (int i = 0, at = channel; i < n; i++, at += 2)
        {
            float t = i * inverse;
            float x = source[at] * (gainFrom + gainSpan * t);
            line[write] = x;
            float y = delayed ? Read(line, mask, write, delayFrom + delaySpan * t) : x;
            // written y plus pole times the gap so a pole of 0 hands y through untouched
            s = shaded ? y + (poleFrom + poleSpan * t) * (s - y) : y;
            l = s + c * (l - s);
            mix[at] += darkened ? s + (rearFrom + rearSpan * t - 1f) * (s - l) : s;
            write = (write + 1) & mask;
        }

        shadow = DspMath.Flush(s);
        shelf = DspMath.Flush(l);
    }

    // delay samples back from the newest, catmull-rom from one sample back
    // under one sample catmull-rom would want a sample that isnt written yet, so a quadratic through the newest three
    // both land on the same sample at exactly one
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static float Read(float[] line, int mask, int newest, float delay)
    {
        if (delay < 1f)
        {
            float a = line[newest];
            float b = line[(newest - 1) & mask];
            float c = line[(newest - 2) & mask];
            return 0.5f * (delay - 1f) * (delay - 2f) * a - delay * (delay - 2f) * b + 0.5f * delay * (delay - 1f) * c;
        }
        int whole = (int)delay;
        float t = delay - whole;
        int at = newest - whole;
        float y0 = line[(at + 1) & mask];
        float y1 = line[at & mask];
        float y2 = line[(at - 1) & mask];
        float y3 = line[(at - 2) & mask];
        float c1 = 0.5f * (y2 - y0);
        float c2 = y0 - 2.5f * y1 + 2f * y2 - 0.5f * y3;
        float c3 = 0.5f * (y3 - y0) + 1.5f * (y1 - y2);
        return ((c3 * t + c2) * t + c1) * t + y1;
    }

    private static float Toward(float from, float to, float step)
    {
        if (to > from + step)
            return from + step;
        if (to < from - step)
            return from - step;
        return to;
    }
}
