// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.IO;

namespace Lumora.Audio;

// MP4 Opus packets in order, one per sample, each played at exactly its samples duration
// the codec keeps state across packets so a seek starts 640 ms short of the target, the pre-roll that lands bit for
// bit on music, see OpusClipDecoder, and throws that away
// a packet that wont decode is silence of its duration and the codec resets on the next -xlinka
internal sealed class Mp4OpusDecoder : ClipDecoder
{
    private const int PreRoll = 30720;

    private readonly Stream _stream;
    private readonly ClipByteReader _reader;
    private readonly Mp4OpusLayout _layout;
    private readonly Mp4SampleTable _table;
    private readonly OpusPacketDecoder _decoder;
    private readonly byte[] _packet;
    private readonly float[] _pcm;
    private readonly int _channels;

    private long _next;
    private int _pcmStart;
    private int _pcmCount;
    private long _position;

    public Mp4OpusDecoder(Stream stream, Mp4OpusLayout layout)
    {
        _stream = stream;
        _layout = layout;
        _table = layout.Table;
        _channels = layout.Channels;
        _decoder = new OpusPacketDecoder(layout.Head);
        _reader = new ClipByteReader(stream, 1 << 15);
        _packet = new byte[Math.Max(16, _table.MaxSize)];
        _pcm = new float[OpusPacket.MaxSamples * _channels];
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
        long target = _layout.SampleAt(decoded);
        _next = _layout.SampleAt(Math.Max(0, decoded - PreRoll));
        while (_next < target)
        {
            if (!Decode())
                return;
        }
        if (!Decode())
            return;
        long within = decoded - _layout.StartOf(target);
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

    // the next packet into the pending output at its samples duration, false past the last
    private bool Decode()
    {
        while (_next < _table.Count)
        {
            long sample = _next++;
            int length = (int)Math.Min(_layout.StartOf(sample + 1) - _layout.StartOf(sample), OpusPacket.MaxSamples);
            if (length <= 0)
                continue;
            int size = _table.Size(sample);
            int frames = 0;
            long offset = _table.Offset(sample);
            if (size > 0 && size <= _packet.Length && offset >= 0 && offset <= _reader.Length - size
                && _reader.ReadAt(offset, _packet.AsSpan(0, size)) == size)
                frames = _decoder.Decode(_packet.AsSpan(0, size), _pcm);
            if (frames <= 0)
            {
                frames = 0;
                _decoder.Reset();
            }
            frames = Math.Min(frames, length);
            if (frames < length)
                _pcm.AsSpan(frames * _channels, (length - frames) * _channels).Clear();
            _pcmStart = 0;
            _pcmCount = length * _channels;
            return true;
        }
        return false;
    }

    public override void Dispose()
    {
        _decoder.Dispose();
        _stream.Dispose();
    }
}
