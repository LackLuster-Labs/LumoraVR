// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Buffers.Binary;
using System.Runtime.CompilerServices;

namespace Lumora.Audio;

// MSB first over one packet or frame
// reads past the end return zeros and set Overrun, so a damaged packet ends with one check, not an exception per field
internal ref struct ClipBits
{
    private readonly ReadOnlySpan<byte> _data;
    private int _bit;

    public ClipBits(ReadOnlySpan<byte> data)
    {
        _data = data;
        _bit = 0;
    }

    public int Position
    {
        readonly get => _bit;
        set => _bit = value;
    }

    public readonly int Length => _data.Length * 8;

    public readonly int Left => _data.Length * 8 - _bit;

    public readonly bool Overrun => _bit > _data.Length * 8;

    // the byte the next bit is in, whole bytes read so far once aligned
    public readonly int BytePosition => (_bit + 7) >> 3;

    // up to 32 bits
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public readonly uint Peek(int count)
    {
        if (count == 0)
            return 0;
        int at = _bit >> 3;
        ulong word;
        if (at + 8 <= _data.Length)
        {
            word = BinaryPrimitives.ReadUInt64BigEndian(_data.Slice(at));
        }
        else
        {
            word = 0;
            for (int i = 0; i < 8; i++)
            {
                word <<= 8;
                if (at + i < _data.Length)
                    word |= _data[at + i];
            }
        }
        return (uint)((word << (_bit & 7)) >> (64 - count));
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public uint Read(int count)
    {
        uint value = Peek(count);
        _bit += count;
        return value;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public bool ReadBit() => Read(1) != 0;

    // two's complement of the given width
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public int ReadSigned(int count)
    {
        if (count == 0)
            return 0;
        uint value = Read(count);
        int shift = 32 - count;
        return (int)(value << shift) >> shift;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void Skip(int count) => _bit += count;

    public void Align() => _bit = (_bit + 7) & ~7;
}
