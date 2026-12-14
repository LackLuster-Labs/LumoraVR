// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.IO;

namespace Lumora.Audio;

// absolute-offset reads through one window, so a walk over frame headers costs one read per window, not per header
internal sealed class ClipByteReader
{
    private readonly Stream _stream;
    private readonly byte[] _window;
    private long _start = -1;
    private int _filled;

    public ClipByteReader(Stream stream, int window = 1 << 16)
    {
        _stream = stream;
        _window = new byte[window];
        Length = stream.Length;
    }

    public long Length { get; }

    public int ReadAt(long offset, Span<byte> into)
    {
        int total = 0;
        while (into.Length > 0 && offset < Length)
        {
            if (offset < _start || offset >= _start + _filled)
                Fill(offset);
            int within = (int)(offset - _start);
            int take = Math.Min(into.Length, _filled - within);
            if (take <= 0)
                break;
            _window.AsSpan(within, take).CopyTo(into);
            into = into[take..];
            offset += take;
            total += take;
        }
        return total;
    }

    public bool TryReadUInt32(long offset, out uint value)
    {
        Span<byte> four = stackalloc byte[4];
        value = 0;
        if (ReadAt(offset, four) != 4)
            return false;
        value = (uint)(four[0] << 24 | four[1] << 16 | four[2] << 8 | four[3]);
        return true;
    }

    private void Fill(long offset)
    {
        _stream.Position = offset;
        _start = offset;
        _filled = 0;
        while (_filled < _window.Length)
        {
            int read = _stream.Read(_window, _filled, _window.Length - _filled);
            if (read <= 0)
                break;
            _filled += read;
        }
    }
}
