// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Numerics;

namespace Lumora.Audio;

// FLAC bytes from one offset on in one buffer so a frame decodes straight out of it
// frames have no fucking length field so decode from whatever follows the header and ask again with more if that was short
internal sealed class FlacByteWindow
{
    private readonly ClipByteReader _reader;
    private byte[] _buffer;
    private long _start;
    private int _count;

    public FlacByteWindow(ClipByteReader reader, long end, int size = 1 << 16)
    {
        _reader = reader;
        End = Math.Min(end, reader.Length);
        _buffer = new byte[size];
    }

    // where frames stop, the files end or where a trailing tag starts
    public long End { get; }

    // offset to as far as the window reaches, at least want bytes unless the end comes first
    public ReadOnlySpan<byte> At(long offset, int want)
    {
        if (offset < 0 || offset >= End)
            return ReadOnlySpan<byte>.Empty;
        int need = (int)Math.Min(want, End - offset);
        if (offset < _start || offset + need > _start + _count)
        {
            if (need > _buffer.Length)
                _buffer = new byte[(int)Math.Min(BitOperations.RoundUpToPowerOf2((uint)need), Array.MaxLength)];
            _start = offset;
            _count = _reader.ReadAt(offset, _buffer.AsSpan(0, (int)Math.Min(_buffer.Length, End - offset)));
        }
        int within = (int)(offset - _start);
        return _buffer.AsSpan(within, _count - within);
    }

    // a copy that leaves the window where it is
    public int Copy(long offset, Span<byte> into)
    {
        if (offset < 0 || offset >= End)
            return 0;
        return _reader.ReadAt(offset, into[..(int)Math.Min(into.Length, End - offset)]);
    }
}
