// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.IO;

namespace Lumora.Audio;

// MP4 ALAC packets in order. packets stand alone, so a seek decodes the packet holding the target and nothing before
// an unreadable packet is silence of a packet's length so the timeline never shifts
internal sealed class AlacClipDecoder : ClipDecoder
{
    private readonly Stream _stream;
    private readonly ClipByteReader _reader;
    private readonly AlacLayout _layout;
    private readonly Mp4SampleTable _table;
    private readonly AlacDecoder _decoder;
    private readonly byte[] _packet;
    private readonly float[] _pcm;
    private readonly int _channels;
    private readonly int _packetFrames;

    private long _next;
    private int _pcmStart;
    private int _pcmCount;
    private long _position;

    public AlacClipDecoder(Stream stream, AlacLayout layout)
    {
        _stream = stream;
        _layout = layout;
        _table = layout.Table;
        _channels = layout.Channels;
        _packetFrames = layout.Config.FrameLength;
        _decoder = new AlacDecoder(layout.Config);
        _reader = new ClipByteReader(stream, 1 << 16);
        _packet = new byte[Math.Max(16, _table.MaxSize)];
        _pcm = new float[_packetFrames * _channels];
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
        _next = decoded / _packetFrames;
        int within = (int)(decoded - _next * _packetFrames);
        if (!Decode())
            return;
        int skip = Math.Min(within * _channels, _pcmCount);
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

    // the next packet into the pending output or silence of a packets length, false past the last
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
            catch (Exception ex) when (ex is InvalidDataException or IndexOutOfRangeException or ArgumentException)
            {
                frames = 0;
            }
        }
        if (frames <= 0)
        {
            frames = _packetFrames;
            _pcm.AsSpan().Clear();
        }
        _pcmStart = 0;
        _pcmCount = frames * _channels;
        return true;
    }

    public override void Dispose() => _stream.Dispose();
}
