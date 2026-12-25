// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using Lumora.Core.Math;
using Lumora.Core.Networking.Sync;
using Lumora.Nexus.Protocol;

namespace Lumora.Core.Networking.Streams;

// quantized form is length-prefixed, size is implied by Count+bits but the reader is shared -xlinka
public class ArrayValueStream<T> : ImplicitStream
{
    protected readonly Sync<int> _count = new();
    protected readonly Sync<bool> _isInterpolated = new();
    protected readonly Sync<float> _interpolationOffset = new();
    protected readonly Sync<ValueEncoding> _encoding = new();
    protected readonly Sync<int> _fullFrameBits = new();
    protected readonly Sync<T> _fullFrameMin = new();
    protected readonly Sync<T> _fullFrameMax = new();

    protected T[] _values = Array.Empty<T>();

    private bool _receivedFirstData;

    // interpolated arrays, fingers, face and the body animation, keep what arrives on the owner's clock and play it on
    // the owner's one playout clock with the rest of the body, see StreamPlayout - xlinka
    private const double SmoothBreak = 0.6;
    private const int RingSize = 32;
    private const int RingMask = RingSize - 1;
    private readonly T[]?[] _ringValues = new T[]?[RingSize];
    private readonly double[] _ringTimes = new double[RingSize];
    private int _ringHead;
    private int _ringCount;
    private StreamPlayout? _playout;

    private static double Now => System.Diagnostics.Stopwatch.GetTimestamp() / (double)System.Diagnostics.Stopwatch.Frequency;

    public int Count
    {
        get => _count.Value;
        set { CheckOwnership(); _count.Value = value; EnsureSize(value); }
    }

    public ValueEncoding Encoding
    {
        get => _encoding.Value;
        set { CheckOwnership(); _encoding.Value = value; }
    }

    public int FullFrameBits
    {
        get => _fullFrameBits.Value;
        set { CheckOwnership(); _fullFrameBits.Value = value; }
    }

    public T FullFrameMin
    {
        get => _fullFrameMin.Value;
        set { CheckOwnership(); _fullFrameMin.Value = value; }
    }

    public T FullFrameMax
    {
        get => _fullFrameMax.Value;
        set { CheckOwnership(); _fullFrameMax.Value = value; }
    }

    public bool IsInterpolated
    {
        get => _isInterpolated.Value;
        set { CheckOwnership(); _isInterpolated.Value = value; }
    }

    public float InterpolationOffset
    {
        get => _interpolationOffset.Value;
        set { CheckOwnership(); _interpolationOffset.Value = value; }
    }

    public T this[int index]
    {
        get => (uint)index < (uint)_values.Length ? _values[index] : default!;
        set
        {
            CheckOwnership();
            EnsureSize(_count.Value);
            if ((uint)index < (uint)_values.Length)
                _values[index] = value;
        }
    }

    public override bool HasValidData => (_receivedFirstData && _values.Length == _count.Value) || IsLocal;

    protected override void OnInit()
    {
        base.OnInit();
        _interpolationOffset.Value = 0.05f;
        _encoding.Value = ValueEncoding.Full;
        _fullFrameBits.Value = 12;
    }

    public void SetInterpolation()
    {
        CheckOwnership();
        _isInterpolated.Value = true;
        _interpolationOffset.Value = 0.05f;
    }

    private void EnsureSize(int count)
    {
        if (count < 0)
            count = 0;
        if (_values.Length != count)
            Array.Resize(ref _values, count);
    }

    public override void Encode(BinaryWriter writer)
    {
        int count = _count.Value;
        EnsureSize(count);

        if (_encoding.Value == ValueEncoding.Bytes && EncodeBytes(writer, count))
            return;

        bool quantized = _encoding.Value == ValueEncoding.Quantized && StreamCoder.SupportsQuantization(typeof(T));
        if (quantized)
        {
            var bw = BitScratch.Writer();
            for (int i = 0; i < count; i++)
                StreamCoder.EncodeQuantized(bw, _values[i], _fullFrameMin.Value, _fullFrameMax.Value, _fullFrameBits.Value);
            var bytes = bw.Packed();
            writer.Write7BitEncodedInt(bytes.Length);
            writer.Write(bytes);
        }
        else
        {
            for (int i = 0; i < count; i++)
                SyncCoder.Encode(writer, _values[i]);
        }
    }

    public override void Decode(BinaryReader reader, StreamMessage message)
    {
        int count = _count.Value;

        if (_encoding.Value == ValueEncoding.Bytes)
        {
            var sample = TakeSample(count);
            if (DecodeBytes(reader, sample))
                Publish(sample, message);
            else
                GiveBack(sample);
            return;
        }

        bool quantized = _encoding.Value == ValueEncoding.Quantized && StreamCoder.SupportsQuantization(typeof(T));
        int length = 0;
        if (quantized)
        {
            length = reader.Read7BitEncodedInt();
            if (length <= 0)
                return;
        }
        var temp = TakeSample(count);
        if (quantized)
        {
            var br = BitScratch.Read(reader, length);
            for (int i = 0; i < count; i++)
                temp[i] = StreamCoder.DecodeQuantized(br, _fullFrameMin.Value, _fullFrameMax.Value, _fullFrameBits.Value);
        }
        else
        {
            for (int i = 0; i < count; i++)
                temp[i] = SyncCoder.Decode<T>(reader);
        }
        Publish(temp, message);
    }

    // a byte per component, false where the type has no byte form and the plain encodings are used
    protected virtual bool EncodeBytes(BinaryWriter writer, int count) => false;

    protected virtual bool DecodeBytes(BinaryReader reader, T[] sample) => false;

    // every encoding ends here, a decoded sample goes into the interpolation or straight in
    protected void Publish(T[] temp, StreamMessage message)
    {
        int count = temp.Length;
        // publish the first sample now, HasValidData flips below and a tracking flag from this batch would show zero
        // quaternions until the next Update
        if (!_receivedFirstData && IsInterpolated)
            _values = (T[])temp.Clone();

        if (IsInterpolated && !IsLocal)
        {
            if (!KeepSample(temp, message.StreamTime))
                GiveBack(temp);
        }
        else
        {
            EnsureSize(count);
            Array.Copy(temp, _values, count);
            GiveBack(temp);
        }

        _receivedFirstData = true;
    }

    // returned once interpolation has passed the sample. Decode and Update both run under the data model lock -xlinka
    private readonly Stack<T[]> _spareSamples = new();

    protected T[] TakeSample(int count)
    {
        while (_spareSamples.Count > 0)
        {
            var spare = _spareSamples.Pop();
            if (spare.Length == count)
                return spare;
        }
        return new T[count];
    }

    protected void GiveBack(T[] sample)
    {
        if (_spareSamples.Count < 4)
            _spareSamples.Push(sample);
    }

    public override void Update()
    {
        if (!IsInterpolated || IsLocal || _ringCount == 0)
            return;

        int newest = (_ringHead + _ringCount - 1) & RingMask;
        if (_ringCount < 2 || Owner == null)
        {
            // InterpolateInto writes into _values, dont alias the buffered sample or later frames interpolate from a
            // pose already fucked with
            CopyOut(_ringValues[newest]!);
            return;
        }
        double play = (_playout ??= StreamPlayout.For(Owner)).Play(Now, World?.Time.UpdateIndex ?? 0);
        if (play >= _ringTimes[newest])
        {
            CopyOut(_ringValues[newest]!);
            return;
        }
        for (int k = _ringCount - 2; k >= 0; k--)
        {
            int i = (_ringHead + k) & RingMask;
            if (play < _ringTimes[i])
                continue;
            int j = (i + 1) & RingMask;
            double span = _ringTimes[j] - _ringTimes[i];
            InterpolateInto(_ringValues[i]!, _ringValues[j]!, span > 1e-9 ? (float)((play - _ringTimes[i]) / span) : 1f);
            return;
        }
        CopyOut(_ringValues[_ringHead]!);
    }

    private void CopyOut(T[] sample)
    {
        EnsureSize(sample.Length);
        Array.Copy(sample, _values, sample.Length);
    }

    // SYNC THREAD, under the data model lock like every decode. false when the sample is not kept and goes back
    private bool KeepSample(T[] value, double time)
    {
        double arrived = Now;
        double gap = 0.0;
        if (_ringCount > 0)
        {
            double newest = _ringTimes[(_ringHead + _ringCount - 1) & RingMask];
            // clock back by over 1s = sender restarted, anything else older is a late packet
            if (time <= newest && time > newest - 1.0)
                return false;
            gap = time - newest;
            if (gap > SmoothBreak || gap < 0.0)
            {
                DropAll();
                gap = 0.0;
            }
        }
        if (_ringCount == RingSize)
        {
            GiveBack(_ringValues[_ringHead]!);
            _ringValues[_ringHead] = null;
            _ringHead = (_ringHead + 1) & RingMask;
            _ringCount--;
        }
        int slot = (_ringHead + _ringCount) & RingMask;
        _ringValues[slot] = value;
        _ringTimes[slot] = time;
        _ringCount++;
        if (Owner != null)
            (_playout ??= StreamPlayout.For(Owner)).Note(time, arrived, gap, GroupIndex);
        return true;
    }

    private void DropAll()
    {
        for (int k = 0; k < _ringCount; k++)
        {
            int i = (_ringHead + k) & RingMask;
            if (_ringValues[i] is { } sample)
                GiveBack(sample);
            _ringValues[i] = null;
        }
        _ringCount = 0;
    }

    private void InterpolateInto(T[] a, T[] b, float lerp)
    {
        int count = System.Math.Min(a.Length, b.Length);
        EnsureSize(count);
        for (int i = 0; i < count; i++)
            _values[i] = InterpolateElement(a[i], b[i], lerp);
    }

    protected virtual T InterpolateElement(T a, T b, float lerp) => lerp < 0.5f ? a : b;

    public override void Dispose()
    {
        DropAll();
        base.Dispose();
    }
}

public class FloatArrayValueStream : ArrayValueStream<float>
{
    protected override float InterpolateElement(float a, float b, float lerp) => a + (b - a) * lerp;

    protected override bool EncodeBytes(BinaryWriter writer, int count)
    {
        Span<float> lo = stackalloc float[1] { _fullFrameMin.Value };
        Span<float> hi = stackalloc float[1] { _fullFrameMax.Value };
        WeightBytes.Write(writer, _values.AsSpan(0, count), lo, hi);
        return true;
    }

    protected override bool DecodeBytes(BinaryReader reader, float[] sample)
    {
        Span<float> lo = stackalloc float[1] { _fullFrameMin.Value };
        Span<float> hi = stackalloc float[1] { _fullFrameMax.Value };
        return WeightBytes.Read(reader, sample, lo, hi);
    }
}

public class Float3ArrayValueStream : ArrayValueStream<float3>
{
    protected override float3 InterpolateElement(float3 a, float3 b, float lerp)
        => new float3(a.x + (b.x - a.x) * lerp, a.y + (b.y - a.y) * lerp, a.z + (b.z - a.z) * lerp);

    protected override bool EncodeBytes(BinaryWriter writer, int count)
    {
        var min = _fullFrameMin.Value;
        var max = _fullFrameMax.Value;
        Span<float> lo = stackalloc float[3] { min.x, min.y, min.z };
        Span<float> hi = stackalloc float[3] { max.x, max.y, max.z };
        WeightBytes.Write(writer, MemoryMarshal.Cast<float3, float>(_values.AsSpan(0, count)), lo, hi);
        return true;
    }

    protected override bool DecodeBytes(BinaryReader reader, float3[] sample)
    {
        var min = _fullFrameMin.Value;
        var max = _fullFrameMax.Value;
        Span<float> lo = stackalloc float[3] { min.x, min.y, min.z };
        Span<float> hi = stackalloc float[3] { max.x, max.y, max.z };
        return WeightBytes.Read(reader, MemoryMarshal.Cast<float3, float>(sample.AsSpan()), lo, hi);
    }
}

// weights quantized across the stream range, only the non-rest components go when thats smaller, else all
// every sample stands alone so loss and thinning need no recovery - xlinka
internal static class WeightBytes
{
    private static byte Quantize(float value, float min, float max)
    {
        if (!(max > min) || float.IsNaN(value))
            return 0;
        return (byte)System.Math.Clamp((int)MathF.Round((value - min) / (max - min) * 255f), 0, 255);
    }

    private static float Dequantize(byte value, float min, float max) => min + (max - min) * value / 255f;

    // values are the components in order, lo and hi the range of each component of one element, repeating
    public static void Write(BinaryWriter writer, ReadOnlySpan<float> values, ReadOnlySpan<float> lo, ReadOnlySpan<float> hi)
    {
        int stride = lo.Length;
        int moved = 0;
        for (int i = 0; i < values.Length; i++)
        {
            int c = i % stride;
            if (Quantize(values[i], lo[c], hi[c]) != Quantize(0f, lo[c], hi[c]))
                moved++;
        }
        bool every = moved * 2 >= values.Length;
        writer.Write7BitEncodedInt((moved << 1) | (every ? 1 : 0));
        int previous = -1;
        for (int i = 0; i < values.Length; i++)
        {
            int c = i % stride;
            byte q = Quantize(values[i], lo[c], hi[c]);
            if (every)
            {
                writer.Write(q);
                continue;
            }
            if (q == Quantize(0f, lo[c], hi[c]))
                continue;
            writer.Write7BitEncodedInt(i - previous - 1);
            writer.Write(q);
            previous = i;
        }
    }

    public static bool Read(BinaryReader reader, Span<float> values, ReadOnlySpan<float> lo, ReadOnlySpan<float> hi)
    {
        int stride = lo.Length;
        int header = reader.Read7BitEncodedInt();
        int moved = header >> 1;
        bool every = (header & 1) != 0;
        if (moved < 0 || moved > values.Length)
            return false;
        if (every)
        {
            for (int i = 0; i < values.Length; i++)
            {
                int c = i % stride;
                values[i] = Dequantize(reader.ReadByte(), lo[c], hi[c]);
            }
            return true;
        }
        for (int i = 0; i < values.Length; i++)
        {
            int c = i % stride;
            values[i] = Dequantize(Quantize(0f, lo[c], hi[c]), lo[c], hi[c]);
        }
        int index = -1;
        for (int k = 0; k < moved; k++)
        {
            index += reader.Read7BitEncodedInt() + 1;
            byte q = reader.ReadByte();
            if ((uint)index >= (uint)values.Length)
                return false;
            int c = index % stride;
            values[index] = Dequantize(q, lo[c], hi[c]);
        }
        return true;
    }
}

public class FloatQArrayValueStream : ArrayValueStream<floatQ>
{
    protected override floatQ InterpolateElement(floatQ a, floatQ b, float lerp)
        => floatQ.Slerp(a, b, lerp);
}
