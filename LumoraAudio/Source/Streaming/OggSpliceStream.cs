// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.IO;

namespace Lumora.Audio;

// header pages then pages from one offset on, for a reader starting mid-file
// the page number jump reads as a resync, so the reader takes its position from the next granule it decodes
// reads go to the file underneath, nothing copied
internal sealed class OggSpliceStream : Stream
{
    private readonly Stream _file;
    private readonly long _headerEnd;
    private readonly long _start;
    private long _position;

    public OggSpliceStream(Stream file, long headerEnd, long start)
    {
        _file = file;
        _headerEnd = headerEnd;
        _start = Math.Max(start, headerEnd);
        Length = headerEnd + (file.Length - _start);
    }

    public override bool CanRead => true;
    public override bool CanSeek => true;
    public override bool CanWrite => false;
    public override long Length { get; }

    public override long Position
    {
        get => _position;
        set => _position = Math.Clamp(value, 0, Length);
    }

    public override int Read(byte[] buffer, int offset, int count) => Read(buffer.AsSpan(offset, count));

    public override int Read(Span<byte> buffer)
    {
        int total = 0;
        while (buffer.Length > 0 && _position < Length)
        {
            long at = _position < _headerEnd ? _position : _start + (_position - _headerEnd);
            long run = _position < _headerEnd ? _headerEnd - _position : Length - _position;
            int want = (int)Math.Min(buffer.Length, run);
            _file.Position = at;
            int read = _file.Read(buffer[..want]);
            if (read <= 0)
                break;
            buffer = buffer[read..];
            _position += read;
            total += read;
        }
        return total;
    }

    public override long Seek(long offset, SeekOrigin origin)
    {
        Position = origin switch
        {
            SeekOrigin.Begin => offset,
            SeekOrigin.Current => _position + offset,
            _ => Length + offset,
        };
        return _position;
    }

    public override void Flush()
    {
    }

    public override void SetLength(long value) => throw new NotSupportedException();
    public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
}
