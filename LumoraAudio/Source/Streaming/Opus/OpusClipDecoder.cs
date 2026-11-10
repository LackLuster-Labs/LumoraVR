// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Buffers.Binary;
using System.IO;

namespace Lumora.Audio;

// Ogg Opus read page by page through the clip's own index
// the index has the timeline position where each page's first packet begins and its last one ends, and the decoder
// syncs to it at both
// a damaged or missing page or an undecodable packet leaves silence of exactly the index's length, so nothing after
// moves
// a seek starts at the packet holding target minus pre-roll, skips the whole packets before it undecoded, and drops
// what it decodes up to the target -xlinka
internal sealed class OpusClipDecoder : ClipDecoder
{
    // decode time before a seek target. RFC 7845 4.6 asks for 80 ms but a cold codecs band energies only halve their
    // error per 20 ms frame so thats not enough
    // at 80 ms music is still up to -21 dBFS off a read from the top, at 240 ms -55 dBFS, from 640 ms every music
    // start lands bit for bit
    // hybrid mode speech keeps a tail near -42 dBFS a while longer, bloody thing
    // a seek pays 2 ms of decode for stereo, 8 ms for 7.1, and seeks are rare -xlinka
    private const int PreRoll = 30720;

    private const int MaxPage = 27 + 255 + 255 * 255;

    private readonly Stream _stream;
    private readonly ClipByteReader _reader;
    private readonly OpusPageIndex _index;
    private readonly OpusPacketDecoder _codec;
    private readonly int _channels;
    private readonly long _frames;
    private readonly long _preSkip;
    private readonly byte[] _page = new byte[MaxPage];
    private readonly float[] _pcm;
    private byte[] _packet = new byte[1 << 14];

    // current page, its number, segment count, next segment and where that segments bytes start
    private int _pageAt = -1;
    private int _segments;
    private int _segment;
    private int _bodyAt;
    private uint _sequence;
    // set once this read lines up with the index at the page's first packet start, and at its end
    private bool _begun;
    private bool _closed;

    // packet being joined across pages. _skipping = the fragment belongs to a packet this read never began
    private int _packetLength;
    private bool _open;
    private bool _skipping;

    // _timeline = position at the end of whats been produced, on the whole decode timeline, pre-skip included
    private long _timeline;
    private long _silence;
    private long _cut;
    private int _pcmAt;
    private int _pcmFrames;
    private long _position;

    public OpusClipDecoder(Stream stream, OpusPageIndex index)
    {
        _stream = stream;
        _reader = new ClipByteReader(stream);
        _index = index;
        _codec = new OpusPacketDecoder(index.Head);
        _channels = index.Head.Channels;
        _frames = index.Frames;
        _preSkip = index.Head.PreSkip;
        _pcm = new float[OpusPacket.MaxSamples * _channels];
        Seek(0);
    }

    public override long Position => _position;

    public override void Seek(long frame)
    {
        frame = Math.Clamp(frame, 0, _frames);
        long target = frame + _preSkip;
        // near the top start at 0, the only start with no settling, and the encoders first frames settle a cold codec slowest
        long goal = target - PreRoll;
        if (goal < PreRoll)
            goal = 0;
        Begin(_index.PageFor(goal), goal);
        Discard(target - _timeline);
        _position = frame;
    }

    public override int Read(Span<float> interleaved)
    {
        int channels = _channels;
        int want = (int)Math.Min(interleaved.Length / channels, _frames - _position);
        int written = 0;
        while (written < want)
        {
            if (_silence > 0)
            {
                int take = (int)Math.Min(_silence, want - written);
                interleaved.Slice(written * channels, take * channels).Clear();
                _silence -= take;
                written += take;
            }
            else if (_pcmFrames > 0)
            {
                int take = Math.Min(_pcmFrames, want - written);
                _pcm.AsSpan(_pcmAt * channels, take * channels).CopyTo(interleaved[(written * channels)..]);
                _pcmAt += take;
                _pcmFrames -= take;
                written += take;
            }
            else if (!Produce())
            {
                break;
            }
        }
        _position += written;
        return written;
    }

    public override void Dispose()
    {
        _codec.Dispose();
        _stream.Dispose();
    }

    // cold start on a page, packets ending before the goal are skipped undecoded
    private void Begin(int page, long goal)
    {
        _codec.Reset();
        _open = _skipping = false;
        _silence = _cut = 0;
        _pcmAt = _pcmFrames = 0;
        _pageAt = -1;
        Load(page);
        long at = Math.Max(_index.Start(page), _index.Before(page));
        if (_skipping)
        {
            // the end of a packet begun on an earlier page
            while (_segment < _segments)
            {
                int size = _page[27 + _segment++];
                _bodyAt += size;
                if (size < 255)
                {
                    _skipping = false;
                    break;
                }
            }
        }
        while (_segment < _segments)
        {
            int segment = _segment, bytes = 0;
            bool ends = false;
            while (segment < _segments)
            {
                int size = _page[27 + segment++];
                bytes += size;
                if (size < 255)
                {
                    ends = true;
                    break;
                }
            }
            if (!ends)
                break;
            int samples = OpusPacket.Samples(_page.AsSpan(_bodyAt, bytes));
            if (at + samples > goal)
                break;
            at += samples;
            _segment = segment;
            _bodyAt += bytes;
        }
        _begun = true;
        _timeline = at;
    }

    private void Discard(long frames)
    {
        while (frames > 0)
        {
            if (_silence > 0)
            {
                long take = Math.Min(_silence, frames);
                _silence -= take;
                frames -= take;
            }
            else if (_pcmFrames > 0)
            {
                int take = (int)Math.Min(_pcmFrames, frames);
                _pcmAt += take;
                _pcmFrames -= take;
                frames -= take;
            }
            else if (!Produce())
            {
                break;
            }
        }
    }

    // next stretch of sound, decoded or silent, into pending output. false at end of stream
    // only called with nothing pending so output stays in order
    private bool Produce()
    {
        while (true)
        {
            if (_pageAt < 0 || _segment >= _segments)
            {
                if (_pageAt >= 0 && !_closed)
                {
                    _closed = true;
                    if (Square(_index.End(_pageAt)))
                        return true;
                }
                if (_pageAt + 1 >= _index.Count)
                    return false;
                Load(_pageAt + 1);
                continue;
            }
            if (!_open && !_skipping)
            {
                if (!_begun)
                {
                    _begun = true;
                    if (Square(_index.Start(_pageAt)))
                        return true;
                }
                _open = true;
                _packetLength = 0;
            }
            bool ends = false;
            while (_segment < _segments)
            {
                int size = _page[27 + _segment++];
                if (!_skipping)
                    Append(size);
                _bodyAt += size;
                if (size < 255)
                {
                    ends = true;
                    break;
                }
            }
            if (!ends)
                continue;
            if (_skipping)
            {
                _skipping = false;
                continue;
            }
            _open = false;
            if (Decode())
                return true;
        }
    }

    // line up with the index position here, a shortfall becomes silence, an overrun gets cut from what follows
    private bool Square(long target)
    {
        if (_timeline > target)
        {
            _cut += _timeline - target;
            _timeline = target;
            return false;
        }
        if (_timeline == target)
            return false;
        long silence = target - _timeline;
        _timeline = target;
        long drop = Math.Min(_cut, silence);
        _cut -= drop;
        _silence = silence - drop;
        return _silence > 0;
    }

    private bool Decode()
    {
        var packet = _packet.AsSpan(0, _packetLength);
        int samples = OpusPacket.Samples(packet);
        // empty packet or bad toc bytes, no sound and takes no time
        if (samples == 0)
            return false;
        int got = _codec.Decode(packet, _pcm);
        if (got != samples)
        {
            // packet that won't decode = silence of its length, then the codec resets
            _pcm.AsSpan(0, samples * _channels).Clear();
            if (got > 0)
                _codec.Reset();
        }
        _timeline += samples;
        int drop = (int)Math.Min(_cut, samples);
        _cut -= drop;
        _pcmAt = drop;
        _pcmFrames = samples - drop;
        return _pcmFrames > 0;
    }

    private void Append(int size)
    {
        if (_packetLength + size > _packet.Length)
            Array.Resize(ref _packet, Math.Max(_packet.Length * 2, _packetLength + size));
        _page.AsSpan(_bodyAt, size).CopyTo(_packet.AsSpan(_packetLength));
        _packetLength += size;
    }

    private void Load(int page)
    {
        bool follows = _pageAt >= 0 && page == _pageAt + 1;
        _pageAt = page;
        _segment = _segments = 0;
        _begun = _closed = false;
        uint last = _sequence;
        if (!Read(_index.Offset(page), out bool continued))
        {
            // damaged page, whatever it ends is silence up to its end, whatever it begins is lost
            _segments = 0;
            _open = _skipping = false;
            _codec.Reset();
            return;
        }
        if (follows && _sequence != last + 1)
        {
            // pages are missing in front of this one
            _open = false;
            _codec.Reset();
        }
        if (continued)
        {
            if (!_open)
                _skipping = true;
        }
        else if (_open)
        {
            // the page before left a packet open that never ends
            _open = false;
            _codec.Reset();
        }
    }

    // reads the page at offset into the page buffer, false if it's cut short or the checksum fails
    private bool Read(long offset, out bool continued)
    {
        continued = false;
        var page = _page.AsSpan();
        if (_reader.ReadAt(offset, page[..27]) != 27 || !page[..4].SequenceEqual("OggS"u8) || page[4] != 0)
            return false;
        int count = page[26];
        if (_reader.ReadAt(offset + 27, page.Slice(27, count)) != count)
            return false;
        int body = 0;
        for (int i = 0; i < count; i++)
            body += page[27 + i];
        if (_reader.ReadAt(offset + 27 + count, page.Slice(27 + count, body)) != body)
            return false;
        _sequence = BinaryPrimitives.ReadUInt32LittleEndian(page[18..]);
        if (!OggCrc.Matches(page[..(27 + count + body)]))
            return false;
        continued = (page[5] & 1) != 0;
        _segments = count;
        _bodyAt = 27 + count;
        return true;
    }
}
