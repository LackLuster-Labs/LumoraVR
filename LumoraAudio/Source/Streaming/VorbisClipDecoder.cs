// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.IO;

namespace Lumora.Audio;

// Ogg Vorbis read straight on from wherever it starts. a reader started at the top is exact
// a seek starts a fresh reader a page or so short of the target on the spliced file, takes its first sound position
// from the page index, and drops frames up to the target
// vorbis keeps nothing between packets but the last half window, so from there every frame matches a read from the
// top bit for bit
// position is counted here, never asked of the reader -xlinka
internal sealed class VorbisClipDecoder : ClipDecoder
{
    // a little room past the page end so the target is never inside the reader's first, silent packet
    private const long Margin = 4096;

    private readonly Stream _file;
    private readonly OggPageIndex _index;
    private readonly int _channels;
    private readonly float[] _discard;
    private NVorbis.VorbisReader? _reader;
    private long _position;

    public VorbisClipDecoder(Stream stream, OggPageIndex index)
    {
        _file = new BufferedStream(stream, 1 << 15);
        _index = index;
        _channels = index.Channels;
        _discard = new float[2048 * _channels];
        Seek(0);
    }

    public override long Position => _position;

    public override void Seek(long frame)
    {
        frame = Math.Clamp(frame, 0, _index.Frames);
        if (!Splice(frame))
        {
            Open(_index.HeaderEnd);
            Skip(frame);
        }
        _position = frame;
    }

    private bool Splice(long frame)
    {
        int page = _index.LastBefore(frame, Margin);
        for (; page > 0; page--)
        {
            if (!_index.TryStart(page, out long offset, out long first) || first > frame)
                continue;
            Open(offset);
            return Skip(frame - first);
        }
        return false;
    }

    private bool Skip(long frames)
    {
        var reader = _reader!;
        while (frames > 0)
        {
            int read = reader.ReadSamples(_discard.AsSpan(0, (int)Math.Min(frames, _discard.Length / _channels) * _channels)) / _channels;
            if (read <= 0)
                return false;
            frames -= read;
        }
        return true;
    }

    private void Open(long start)
    {
        _reader?.Dispose();
        _reader = new NVorbis.VorbisReader(new OggSpliceStream(_file, _index.HeaderEnd, start), false);
    }

    public override int Read(Span<float> interleaved)
    {
        var reader = _reader;
        int frames = (int)Math.Min(interleaved.Length / _channels, Math.Max(0, _index.Frames - _position));
        if (reader == null || frames <= 0)
            return 0;
        int read = reader.ReadSamples(interleaved[..(frames * _channels)]) / _channels;
        VorbisChannelOrder.ToUsual(interleaved[..(read * _channels)], _channels);
        _position += read;
        return read;
    }

    public override void Dispose()
    {
        _reader?.Dispose();
        _file.Dispose();
    }
}
