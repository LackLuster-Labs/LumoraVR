// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;

namespace Lumora.Audio;

// not thread-safe, owner locks round Put/Read across threads and that covers the readers position too -xlinka
public sealed class CircularAudioBuffer<S> where S : unmanaged, IAudioSample<S>
{
    private readonly S[] _data;
    private long _globalIndex;
    private int _head;

    public CircularAudioBuffer(int length, CircularAudioBuffer<S>? initializeWith = null)
    {
        if (length <= 0) throw new ArgumentOutOfRangeException(nameof(length));
        _data = new S[length];
        if (initializeWith != null)
        {
            // carry over what the old buffer held so a resize mid-stream doesn't drop out
            int carry = Math.Min(length, initializeWith.AvailableSamples(initializeWith.StartGlobalIndex));
            long from = initializeWith._globalIndex - carry;
            initializeWith.Read(_data.AsSpan(0, carry), ref from);
            _head = carry % length;
            _globalIndex = initializeWith._globalIndex;
        }
    }

    public int Length => _data.Length;

    // next write index, [GlobalIndex - Length, GlobalIndex) is readable
    public long GlobalIndex => _globalIndex;

    public long StartGlobalIndex => Math.Max(0L, _globalIndex - _data.Length);

    // samples left for a reader at lastIndex before it hits the writer
    public int AvailableSamples(long lastIndex)
    {
        long available = _globalIndex - Math.Max(lastIndex, StartGlobalIndex);
        return (int)Math.Clamp(available, 0, _data.Length);
    }

    public void Put(ReadOnlySpan<S> source)
    {
        for (int i = 0; i < source.Length; i++)
        {
            _data[_head] = source[i];
            _head = _head + 1 == _data.Length ? 0 : _head + 1;
        }
        _globalIndex += source.Length;
    }

    // rate 1 read, advances globalPosition
    // returns samples available, caller fills the rest with silence and counts it as an underrun
    public int Read(Span<S> target, ref long globalPosition)
    {
        if (globalPosition < StartGlobalIndex)
            globalPosition = StartGlobalIndex;
        int available = AvailableSamples(globalPosition);
        int count = Math.Min(available, target.Length);
        int readIndex = IndexOf(globalPosition);
        for (int i = 0; i < count; i++)
        {
            target[i] = _data[readIndex];
            readIndex = readIndex + 1 == _data.Length ? 0 : readIndex + 1;
        }
        globalPosition += count;
        return count;
    }

    // caller guarantees StartGlobalIndex <= globalPosition < GlobalIndex
    public S this[long globalPosition] => _data[IndexOf(globalPosition)];

    public void Put(ReadOnlySpan<S> source, ref double position, ref S lastSample, double rate)
    {
        if (source.Length == 0) return;
        if (!(rate > 0.0) || double.IsInfinity(rate)) rate = 1.0;
        // below -1 is older than the one kept carry sample
        if (!(position >= -1.0)) position = -1.0;

        int last = source.Length - 1;
        while (position <= last)
        {
            int index = (int)Math.Floor(position);
            float fraction = (float)(position - index);
            S a = index < 0 ? lastSample : source[index];
            // index == last only at fraction 0, so b never gets weight there
            S b = index < last ? source[index + 1] : a;
            _data[_head] = a.LerpTo(b, fraction);
            _head = _head + 1 == _data.Length ? 0 : _head + 1;
            _globalIndex++;
            position += rate;
        }

        lastSample = source[last];
        // rebase cursor onto the next call's span, lands in (-1, rate - 1]
        position -= source.Length;
    }

    // linear interp read, rate = buffer samples per output sample
    // position is the fractional cursor past globalPosition, lastSample the one before it
    // returns samples produced, under target.Length = ran dry
    public int Read(Span<S> target, ref long globalPosition, double rate, ref double position, ref S lastSample)
    {
        if (target.Length == 0) return 0;
        if (!(rate > 0.0) || double.IsInfinity(rate)) rate = 1.0;

        if (!(position >= 0.0) || position >= 1.0)
        {
            double whole = Math.Floor(position);
            if (double.IsNaN(whole) || double.IsInfinity(whole))
            {
                position = 0.0;
            }
            else
            {
                globalPosition += (long)whole;
                position -= whole;
            }
        }

        if (globalPosition < StartGlobalIndex)
        {
            globalPosition = StartGlobalIndex;
            position = 0.0;
        }

        int produced = 0;
        while (produced < target.Length)
        {
            // both lerp ends must already be written, so the newest sample is held back a call
            // one sample of latency, not a drop
            if (globalPosition + 1 >= _globalIndex) break;
            S a = _data[IndexOf(globalPosition)];
            S b = _data[IndexOf(globalPosition + 1)];
            target[produced++] = a.LerpTo(b, (float)position);
            position += rate;
            if (position >= 1.0)
            {
                double whole = Math.Floor(position);
                globalPosition += (long)whole;
                position -= whole;
            }
        }

        if (produced > 0 && globalPosition >= StartGlobalIndex && globalPosition < _globalIndex)
            lastSample = _data[IndexOf(globalPosition)];
        return produced;
    }

    public void Clear()
    {
        Array.Clear(_data, 0, _data.Length);
        _head = 0;
        _globalIndex = 0;
    }

    private int IndexOf(long globalPosition)
    {
        long behind = _globalIndex - globalPosition;
        int index = (int)((_head - behind) % _data.Length);
        return index < 0 ? index + _data.Length : index;
    }
}
