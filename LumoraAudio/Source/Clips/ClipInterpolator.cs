// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace Lumora.Audio;

// reads a clip between samples, one player, on the thread that reads its tap
// windowed sinc, flat to ~17 kHz at 44.1 kHz in every phase. a two-point blend lost 3 dB at 11 kHz half a sample in
// which is shit
// whole-frame position = the frame itself
// played faster than native the cutoff drops with speed and the kernel widens so pitching up doesnt fold the top back
// down as noise
// each source frame gets fetched from the tap once and kept twice per channel so the taps round any position are
// contiguous -xlinka
public sealed class ClipInterpolator<S> where S : unmanaged, IAudioSample<S>
{
    // frames kept, past the widest kernel plus room for a fast step between reads
    private const int RingFrames = 256;
    private const int RingMask = RingFrames - 1;

    private static readonly int ChannelCount = Unsafe.SizeOf<S>() / sizeof(float);

    // channel c, slot s: _ring[c * 2R + s] and _ring[c * 2R + s + R] hold the same frame
    private readonly float[] _ring = new float[ChannelCount * RingFrames * 2];
    private readonly float[] _coefficients = new float[ClipKernels.MaxTaps];
    private ClipTap? _tap;
    private long _from;
    private long _to;

    // forget what was fetched, next read fetches its frames again
    public void Reset() => _tap = null;

    // position in frames from clip start. looping wraps taps round the end, else past either end is silence
    // channels = how many leading channels carry sound, the rest are skipped
    public S At(ClipTap tap, double position, double step, int frames, bool loop, int channels = int.MaxValue)
    {
        if (frames <= 0 || !double.IsFinite(position))
            return default;
        double whole = Math.Floor(position);
        long index = (long)whole;
        float fraction = (float)(position - whole);
        var kernel = ClipKernels.For(step);
        if (!ReferenceEquals(tap, _tap))
        {
            _tap = tap;
            _from = _to = index;
        }

        if (fraction == 0f && kernel.Exact)
            return Fetch(index, frames, loop);

        int taps = kernel.Taps;
        long first = index - (taps / 2 - 1);
        Cover(first, first + taps, frames, loop);

        var table = kernel.Table;
        float phase = fraction * ClipKernels.Phases;
        int row = (int)phase;
        if (row >= ClipKernels.Phases)
            row = ClipKernels.Phases - 1;
        float blend = phase - row;
        var a = table.AsSpan(row * taps, taps);
        var b = table.AsSpan((row + 1) * taps, taps);
        var c = _coefficients.AsSpan(0, taps);
        int width = Vector<float>.Count;
        var weight = new Vector<float>(blend);
        int j = 0;
        for (; j + width <= taps; j += width)
        {
            var va = new Vector<float>(a.Slice(j));
            var vb = new Vector<float>(b.Slice(j));
            (va + (vb - va) * weight).CopyTo(c.Slice(j));
        }
        for (; j < taps; j++)
            c[j] = a[j] + (b[j] - a[j]) * blend;

        S result = default;
        var into = MemoryMarshal.CreateSpan(ref Unsafe.As<S, float>(ref result), ChannelCount);
        int start = (int)(first & RingMask);
        int used = Math.Min(channels, ChannelCount);
        for (int channel = 0; channel < used; channel++)
            into[channel] = Dot(c, _ring.AsSpan(channel * RingFrames * 2 + start, taps));
        return result;
    }

    private static float Dot(ReadOnlySpan<float> a, ReadOnlySpan<float> b)
    {
        int width = Vector<float>.Count;
        var sum = Vector<float>.Zero;
        int j = 0;
        for (; j + width <= a.Length; j += width)
            sum += new Vector<float>(a.Slice(j)) * new Vector<float>(b.Slice(j));
        float total = Vector.Sum(sum);
        for (; j < a.Length; j++)
            total += a[j] * b[j];
        return total;
    }

    // ring holds [first, end) after this
    // a short step back (reverse playback) fetches in front of what's held, further than the ring either way restarts it
    private void Cover(long first, long end, int frames, bool loop)
    {
        if (first < _from)
        {
            if (_to - first > RingFrames)
            {
                _from = _to = first;
            }
            else
            {
                while (_from > first)
                {
                    _from--;
                    Store(_from, Fetch(_from, frames, loop));
                }
            }
        }
        if (end - _to > RingFrames)
            _from = _to = first;
        while (_to < end)
        {
            Store(_to, Fetch(_to, frames, loop));
            _to++;
        }
        if (_to - _from > RingFrames)
            _from = _to - RingFrames;
    }

    private void Store(long index, S frame)
    {
        var values = MemoryMarshal.CreateReadOnlySpan(ref Unsafe.As<S, float>(ref frame), ChannelCount);
        int slot = (int)(index & RingMask);
        for (int channel = 0; channel < ChannelCount; channel++)
        {
            int at = channel * RingFrames * 2 + slot;
            _ring[at] = values[channel];
            _ring[at + RingFrames] = values[channel];
        }
    }

    private S Fetch(long index, int frames, bool loop)
    {
        if (loop)
        {
            index %= frames;
            if (index < 0)
                index += frames;
        }
        else if (index < 0 || index >= frames)
        {
            return default;
        }
        if (typeof(S) == typeof(StereoSample))
        {
            StereoSample stereo = _tap!.FrameAt((int)index);
            return Unsafe.As<StereoSample, S>(ref stereo);
        }
        WideSample wide = _tap!.WideFrameAt((int)index);
        return Unsafe.As<WideSample, S>(ref wide);
    }
}
