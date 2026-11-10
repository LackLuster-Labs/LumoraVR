// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.IO;

namespace Lumora.Audio;

// MP4 FLAC frames in order, one per sample. frames stand alone, a seek decodes the frame holding the target and
// nothing before
// each frame plays exactly its samples duration, unreadable = silence of that length, wrong length = cut or padded,
// so the declared timeline never shifts
internal sealed class Mp4FlacDecoder : ClipDecoder
{
    private readonly Stream _stream;
    private readonly ClipByteReader _reader;
    private readonly Mp4FlacLayout _layout;
    private readonly Mp4SampleTable _table;
    private readonly FlacFrameDecoder _decoder;
    private readonly byte[] _packet;
    private readonly float[] _pcm;
    private readonly int _channels;

    private long _next;
    private int _pcmStart;
    private int _pcmCount;
    private long _position;

    public Mp4FlacDecoder(Stream stream, Mp4FlacLayout layout)
    {
        _stream = stream;
        _layout = layout;
        _table = layout.Table;
        _channels = layout.Channels;
        var info = layout.Info;
        _decoder = new FlacFrameDecoder(in info);
        _reader = new ClipByteReader(stream, 1 << 16);
        _packet = new byte[Math.Max(16, _table.MaxSize)];
        _pcm = new float[Math.Max(16, layout.LongestFrame) * _channels];
        Seek(0);
    }

    public override long Position => _position;

    public override void Seek(long frame)
    {
        frame = Math.Clamp(frame, 0, _layout.Frames);
        _position = frame;
        _pcmStart = _pcmCount = 0;
        if (frame >= _layout.Frames)
        {
            _next = _table.Count;
            return;
        }
        long decoded = frame + _layout.Priming;
        _next = _layout.SampleAt(decoded);
        long within = decoded - _layout.StartOf(_next);
        if (!Decode())
            return;
        int skip = (int)Math.Min(within * _channels, _pcmCount);
        _pcmStart = skip;
        _pcmCount -= skip;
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

    // the next frame into the pending output at its samples duration, false past the last
    private bool Decode()
    {
        while (_next < _table.Count)
        {
            long sample = _next++;
            int length = (int)(_layout.StartOf(sample + 1) - _layout.StartOf(sample));
            if (length <= 0)
                continue;
            int size = _table.Size(sample);
            int frames = 0;
            long offset = _table.Offset(sample);
            if (size > 0 && size <= _packet.Length && offset >= 0 && offset <= _reader.Length - size
                && _reader.ReadAt(offset, _packet.AsSpan(0, size)) == size)
            {
                try
                {
                    frames = _decoder.DecodeFrame(_packet.AsSpan(0, size), _pcm.AsSpan(0, length * _channels));
                }
                catch (Exception ex) when (ex is InvalidDataException or IndexOutOfRangeException or ArgumentException)
                {
                    frames = 0;
                }
            }
            if (frames < length)
                _pcm.AsSpan(frames * _channels, (length - frames) * _channels).Clear();
            _pcmStart = 0;
            _pcmCount = length * _channels;
            return true;
        }
        return false;
    }

    public override void Dispose() => _stream.Dispose();
}
