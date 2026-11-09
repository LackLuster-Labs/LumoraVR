// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Lumora.Core.Networking.Sync;

namespace Lumora.Core.Networking.Streams;

// element bytes go on the wire raw through a span reinterpret, no per-type coder. sends explicitly with Period 0 once
// MinimumLengthToTransmit is buffered -xlinka
public abstract class BufferStream<T> : Stream where T : unmanaged
{
    public const int MaxBufferBytes = 10 * 1024 * 1024;

    protected readonly Sync<int> _maxBufferSize = new();
    protected readonly Sync<int> _minimumLengthToTransmit = new();
    protected readonly Sync<int> _transmitGranularity = new();

    private readonly Queue<T> _buffer = new();

    public int Size => _buffer.Count;

    public override bool HasValidData => _buffer.Count > 0;

    public override uint Period => 0u;
    public override uint Phase => 0u;

    // bytes buffered before the oldest elements drop, 0 = the safety cap
    public int MaxBufferSize
    {
        get => _maxBufferSize.Value;
        set { CheckOwnership(); _maxBufferSize.Value = value; }
    }

    public int MinimumLengthToTransmit
    {
        get => _minimumLengthToTransmit.Value;
        set { CheckOwnership(); _minimumLengthToTransmit.Value = value; }
    }

    // only whole multiples of this are sent per tick, 1 = no granularity
    public int TransmitGranularity
    {
        get => _transmitGranularity.Value;
        set { CheckOwnership(); _transmitGranularity.Value = value; }
    }

    protected override void OnInit()
    {
        base.OnInit();
        _maxBufferSize.Value = 0; // 0 -> safety cap
        _minimumLengthToTransmit.Value = 1;
        _transmitGranularity.Value = 1;
    }

    // oldest elements drop past capacity
    public void Write(T[] data)
    {
        CheckOwnership();
        if (data == null)
            return;

        int cap = MaxElements();
        foreach (var value in data)
        {
            _buffer.Enqueue(value);
            while (_buffer.Count > cap)
                _buffer.Dequeue();
        }
    }

    public int Read(T[] destination, int count)
    {
        int n = System.Math.Min(count, _buffer.Count);
        for (int i = 0; i < n; i++)
            destination[i] = _buffer.Dequeue();
        return n;
    }

    public void Clear() => _buffer.Clear();

    public override bool IsExplicitUpdatePoint(ulong timePoint)
    {
        return _buffer.Count >= System.Math.Max(1, MinimumLengthToTransmit);
    }

    public override void Encode(BinaryWriter writer)
    {
        int granularity = System.Math.Max(1, TransmitGranularity);
        int count = _buffer.Count - (_buffer.Count % granularity);

        var elements = new T[count];
        for (int i = 0; i < count; i++)
            elements[i] = _buffer.Dequeue();

        // raw element bytes, platform-endian. peers share endianness in practice -xlinka
        var bytes = MemoryMarshal.AsBytes<T>(elements);
        writer.Write7BitEncodedInt(bytes.Length);
        writer.Write(bytes);
    }

    public override void Decode(BinaryReader reader, StreamMessage message)
    {
        int byteCount = reader.Read7BitEncodedInt();
        if (byteCount <= 0 || byteCount > MaxBufferBytes)
            return;

        var bytes = reader.ReadBytes(byteCount);
        var elements = MemoryMarshal.Cast<byte, T>(bytes);

        int cap = MaxElements();
        foreach (var value in elements)
        {
            _buffer.Enqueue(value);
            while (_buffer.Count > cap)
                _buffer.Dequeue();
        }
    }

    private int MaxElements()
    {
        int maxBytes = MaxBufferSize <= 0 ? MaxBufferBytes : System.Math.Min(MaxBufferSize, MaxBufferBytes);
        return System.Math.Max(1, maxBytes / Unsafe.SizeOf<T>());
    }
}

public class ByteBufferStream : BufferStream<byte> { }

public class SbyteBufferStream : BufferStream<sbyte> { }

public class ShortBufferStream : BufferStream<short> { }

public class UshortBufferStream : BufferStream<ushort> { }

public class IntBufferStream : BufferStream<int> { }

public class UintBufferStream : BufferStream<uint> { }

public class LongBufferStream : BufferStream<long> { }

public class UlongBufferStream : BufferStream<ulong> { }

public class FloatBufferStream : BufferStream<float> { }

public class DoubleBufferStream : BufferStream<double> { }

public class CharBufferStream : BufferStream<char> { }

public class BoolBufferStream : BufferStream<bool> { }

public class DecimalBufferStream : BufferStream<decimal> { }
