// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.IO;

namespace Lumora.Audio;

// MP4 AAC samples in order, one block each
// a block overlaps the one before, so a seek decodes that one first and throws it away, from there every frame equals
// a read from the top
// an unreadable sample is a block of silence and the decoder resets on the next, so the timeline never shifts -xlinka
internal sealed class Mp4ClipDecoder : ClipDecoder
{
    private readonly Stream _stream;
    private readonly ClipByteReader _reader;
    private readonly Mp4AacLayout _layout;
    private readonly Mp4SampleTable _table;
    private readonly AacDecoder _decoder;
    private readonly byte[] _packet;
    private readonly float[] _pcm;
    private readonly int _channels;
    private readonly int _blockFrames;

    private long _next;
    private int _pcmStart;
    private int _pcmCount;
    private long _position;

    public Mp4ClipDecoder(Stream stream, Mp4AacLayout layout)
    {
        _stream = stream;
        _layout = layout;
        _table = layout.Table;
        _channels = layout.Channels;
        _blockFrames = layout.Config.FrameLength;
        _decoder = new AacDecoder(layout.Config);
        _reader = new ClipByteReader(stream, 1 << 15);
        _packet = new byte[Math.Max(16, _table.MaxSize)];
        _pcm = new float[_blockFrames * _channels];
        Seek(0);
    }

    public override long Position => _position;

    public override void Seek(long frame)
    {
        frame = Math.Clamp(frame, 0, _layout.Frames);
        _position = frame;
        _pcmStart = _pcmCount = 0;
        _decoder.Reset();
        if (frame >= _layout.Frames)
        {
            _next = _table.Count;
            return;
        }
        long decoded = frame + _layout.Priming;
        long block = decoded / _blockFrames;
        int within = (int)(decoded - block * _blockFrames);
        _next = Math.Max(0, block - 1);
        if (block > 0)
            Decode();
        if (!Decode())
            return;
        _pcmStart = within * _channels;
        _pcmCount -= within * _channels;
    }

    public override int Read(Span<float> interleaved)
    {
        int frames = interleaved.Length / _channels;
        int written = 0;
        long end = _layout.Frames;
        while (written < frames && _position < end)
        {
            if (_pcmCount == 0 && !Decode())
                break;
            int take = (int)Math.Min(Math.Min(frames - written, _pcmCount / _channels), end - _position);
            if (take <= 0)
                break;
            _pcm.AsSpan(_pcmStart, take * _channels).CopyTo(interleaved.Slice(written * _channels));
            _pcmStart += take * _channels;
            _pcmCount -= take * _channels;
            written += take;
            _position += take;
        }
        return written;
    }

    // the next sample into the pending output or silence of its length, false past the last
    private bool Decode()
    {
        if (_next >= _table.Count)
            return false;
        long sample = _next++;
        int size = _table.Size(sample);
        int frames = 0;
        long offset = _table.Offset(sample);
        if (size > 0 && size <= _packet.Length && offset >= 0 && offset <= _reader.Length - size
            && _reader.ReadAt(offset, _packet.AsSpan(0, size)) == size)
        {
            try
            {
                frames = _decoder.Decode(_packet.AsSpan(0, size), _pcm);
            }
            catch (Exception ex) when (ex is InvalidDataException or EndOfStreamException or IndexOutOfRangeException or ArgumentException)
            {
                frames = 0;
            }
        }
        if (frames != _blockFrames)
        {
            _pcm.AsSpan().Clear();
            _decoder.Reset();
        }
        _pcmStart = 0;
        _pcmCount = _pcm.Length;
        return true;
    }

    public override void Dispose() => _stream.Dispose();
}
