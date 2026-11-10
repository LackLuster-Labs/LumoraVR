// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.IO;
using NLayer;

namespace Lumora.Audio;

// MP3 through the frame decoder one frame at a time, framed by the clip's own index
// every frame counts its full sample count on the timeline even when it decodes to nothing, so a seek never shifts
// what follows
// THE RESERVOIR IS JOINED HERE, NOT IN THE DECODER. the fucking decoder's main data ring counts as empty whenever the
// last frame ended exactly on the wrap, and the next frame decodes to no samples
// at 192 kbps that's every 2048th frame, 24 ms gone each time, and where it lands depends on where decoding started,
// so a seek and a straight read disagree
// each Layer III frame goes in with the bytes it borrows from earlier frames already in front of its own and
// main_data_begin zeroed, so that ring never has anything to wrap -xlinka
internal sealed class MpegClipDecoder : ClipDecoder
{
    private const int Held = 2048;

    private readonly Stream _stream;
    private readonly ClipByteReader _reader;
    private readonly MpegFrameIndex _index;
    private readonly MpegFrameDecoder _decoder = new();
    private readonly MpegFrameData _frame = new();
    private readonly byte[] _raw = new byte[8192];
    private readonly byte[] _held = new byte[Held];
    private readonly float[] _pcm = new float[2304];
    private readonly float[] _scratch = new float[2304];
    private readonly int _channels;

    private int _heldLength;
    private long _nextOffset;
    private bool _tagSkipped = true;
    private int _pcmStart;
    private int _pcmCount;
    private long _position;
    private bool _ended;

    public MpegClipDecoder(Stream stream, MpegFrameIndex index)
    {
        _stream = stream;
        _reader = new ClipByteReader(stream);
        _index = index;
        _channels = index.Channels;
        Seek(0);
    }

    public override long Position => _position;

    public override void Seek(long frame)
    {
        frame = Math.Clamp(frame, 0, _index.OutputFrames);
        long raw = frame + _index.Delay;
        long holding = FrameHolding(raw, out long holdingSample);
        long start = Math.Max(0, holding - _index.Priming);

        _index.Entry(start, out long offset, out _, out long number);
        bool skipped = true;
        while (number < start && MpegFrameIndex.Next(_reader, ref offset, true, ref skipped, out var header))
        {
            offset += header.FrameLength;
            number++;
        }

        _nextOffset = offset;
        _decoder.Reset();
        _heldLength = 0;
        _pcmStart = _pcmCount = 0;
        _ended = false;
        _position = frame;
        for (long n = start; n < holding; n++)
        {
            if (!Fill())
                return;
        }
        if (!Fill())
            return;
        int skip = (int)Math.Clamp(raw - holdingSample, 0, _pcmCount / _channels) * _channels;
        _pcmStart = skip;
        _pcmCount -= skip;
    }

    // frame number holding a raw sample, plus the sample that frame starts on
    private long FrameHolding(long raw, out long sample)
    {
        _index.Entry(_index.EntryForSample(raw), out long at, out sample, out long number);
        bool skipped = true;
        while (MpegFrameIndex.Next(_reader, ref at, true, ref skipped, out var header) && sample + header.SampleCount <= raw)
        {
            sample += header.SampleCount;
            at += header.FrameLength;
            number++;
        }
        return number;
    }

    public override int Read(Span<float> interleaved)
    {
        int frames = interleaved.Length / _channels;
        int written = 0;
        long end = _index.OutputFrames;
        while (written < frames && _position < end)
        {
            if (_pcmCount == 0 && !Fill())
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

    // decodes the next frame into pending output, false at EOF
    private bool Fill()
    {
        if (!Step(out var header, out int length))
            return false;
        int samples = header.SampleCount;
        int produced = 0;
        if (Compose(header, length))
        {
            try
            {
                produced = _decoder.DecodeFrame(_frame, _scratch);
            }
            catch (Exception ex) when (ex is InvalidDataException or EndOfStreamException or IndexOutOfRangeException or ArgumentException)
            {
                _decoder.Reset();
                produced = 0;
            }
        }
        Keep(header, length);

        int frameChannels = header.Channels;
        var target = _pcm.AsSpan(0, samples * _channels);
        if (produced < samples * frameChannels)
        {
            target.Clear();
        }
        else if (frameChannels == _channels)
        {
            _scratch.AsSpan(0, target.Length).CopyTo(target);
        }
        else if (frameChannels == 1)
        {
            for (int i = 0; i < samples; i++)
                target[2 * i] = target[2 * i + 1] = _scratch[i];
        }
        else
        {
            for (int i = 0; i < samples; i++)
                target[i] = _scratch[2 * i];
        }
        _pcmStart = 0;
        _pcmCount = target.Length;
        return true;
    }

    // builds the frame the decoder gets. Layer III = borrowed bytes in front of its own, main_data_begin zeroed
    // false if it borrows more than weve seen, only right after a seek
    private bool Compose(MpegFrameHeader header, int length)
    {
        int head = 4 + (header.HasCrc ? 2 : 0);
        if (header.Layer != MpegLayer.LayerIII)
        {
            _raw.AsSpan(0, length).CopyTo(_frame.Buffer);
            _frame.Load(header, length);
            return true;
        }
        int side = header.SideInfoLength;
        if (length < head + side)
            return false;
        int borrowed = header.Version == MpegVersion.Version1
            ? (_raw[head] << 1) | (_raw[head + 1] >> 7)
            : _raw[head];
        if (borrowed > _heldLength)
            return false;

        var into = _frame.Buffer;
        _raw.AsSpan(0, head + side).CopyTo(into);
        into[head] = 0;
        if (header.Version == MpegVersion.Version1)
            into[head + 1] &= 0x7F;
        _held.AsSpan(_heldLength - borrowed, borrowed).CopyTo(into.AsSpan(head + side));
        int own = length - head - side;
        _raw.AsSpan(head + side, own).CopyTo(into.AsSpan(head + side + borrowed));
        _frame.Load(header, head + side + borrowed + own);
        return true;
    }

    // keeps a Layer III frame's own main data for later frames to borrow
    private void Keep(MpegFrameHeader header, int length)
    {
        if (header.Layer != MpegLayer.LayerIII)
            return;
        int from = 4 + (header.HasCrc ? 2 : 0) + header.SideInfoLength;
        int own = length - from;
        if (own <= 0)
            return;
        if (own >= Held)
        {
            _raw.AsSpan(length - Held, Held).CopyTo(_held);
            _heldLength = Held;
            return;
        }
        int keep = Math.Min(_heldLength, Held - own);
        if (keep < _heldLength)
            _held.AsSpan(_heldLength - keep, keep).CopyTo(_held);
        _raw.AsSpan(from, own).CopyTo(_held.AsSpan(keep));
        _heldLength = keep + own;
    }

    // frame at the read position into the raw buffer, advances the read position past it
    private bool Step(out MpegFrameHeader header, out int length)
    {
        header = default;
        length = 0;
        if (_ended)
            return false;
        long at = _nextOffset;
        if (!MpegFrameIndex.Next(_reader, ref at, true, ref _tagSkipped, out header))
        {
            _ended = true;
            return false;
        }
        length = header.FrameLength;
        if (_reader.ReadAt(at, _raw.AsSpan(0, length)) != length)
        {
            _ended = true;
            return false;
        }
        _nextOffset = at + length;
        return true;
    }

    public override void Dispose() => _stream.Dispose();
}
