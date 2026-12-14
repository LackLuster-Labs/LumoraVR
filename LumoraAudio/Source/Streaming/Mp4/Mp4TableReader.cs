// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;

namespace Lumora.Audio;

// big endian fields read in order from one stretch of the file, a few KB at a time
// one table at a time, tables read in step would refill the byte reader's window on every switch
internal sealed class Mp4TableReader
{
    private readonly ClipByteReader _reader;
    private readonly byte[] _buffer = new byte[4096];
    private long _next;
    private long _end;
    private int _at;
    private int _filled;

    public Mp4TableReader(ClipByteReader reader)
    {
        _reader = reader;
    }

    public long Left => _end - _next + (_filled - _at);

    public void Start(long position, long end)
    {
        _next = position;
        _end = end;
        _at = _filled = 0;
    }

    public void Start(Mp4Box box, int skip = 0) => Start(box.Body + skip, box.End);

    public bool TryRead(Span<byte> into)
    {
        for (int i = 0; i < into.Length; i++)
        {
            if (_at == _filled && !Fill())
                return false;
            into[i] = _buffer[_at++];
        }
        return true;
    }

    public bool TryReadUInt8(out int value)
    {
        value = 0;
        if (_at == _filled && !Fill())
            return false;
        value = _buffer[_at++];
        return true;
    }

    public bool TryReadUInt16(out int value)
    {
        Span<byte> two = stackalloc byte[2];
        value = 0;
        if (!TryRead(two))
            return false;
        value = two[0] << 8 | two[1];
        return true;
    }

    public bool TryReadUInt32(out uint value)
    {
        value = 0;
        if (_filled - _at >= 4)
        {
            value = (uint)(_buffer[_at] << 24 | _buffer[_at + 1] << 16 | _buffer[_at + 2] << 8 | _buffer[_at + 3]);
            _at += 4;
            return true;
        }
        Span<byte> four = stackalloc byte[4];
        if (!TryRead(four))
            return false;
        value = (uint)(four[0] << 24 | four[1] << 16 | four[2] << 8 | four[3]);
        return true;
    }

    public bool TryReadUInt64(out ulong value)
    {
        value = 0;
        if (!TryReadUInt32(out uint high) || !TryReadUInt32(out uint low))
            return false;
        value = (ulong)high << 32 | low;
        return true;
    }

    public bool Skip(long count)
    {
        long buffered = _filled - _at;
        if (count <= buffered)
        {
            _at += (int)count;
            return true;
        }
        count -= buffered;
        _at = _filled = 0;
        if (count > _end - _next)
        {
            _next = _end;
            return false;
        }
        _next += count;
        return true;
    }

    private bool Fill()
    {
        long left = _end - _next;
        if (left <= 0)
            return false;
        int want = (int)Math.Min(_buffer.Length, left);
        int got = _reader.ReadAt(_next, _buffer.AsSpan(0, want));
        if (got <= 0)
        {
            _next = _end;
            return false;
        }
        _next += got;
        _at = 0;
        _filled = got;
        return true;
    }
}
