// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.IO;

namespace Lumora.Audio;

// raw AAC files blocks decoded in order. a frame can hold several blocks, each handed over as exactly its own bytes
// like an MP4 sample, since noise substitution is seeded from them
// with check words the frame header lists where each starts, without them a second decoder reads a block once to find
// its end, lovely
// a seek decodes from the frame holding the block before the target because the overlap needs it, and drops what
// comes before the target
// an unreadable frame or block is silence of its own length -xlinka
internal sealed class AdtsClipDecoder : ClipDecoder
{
    private const int MaxFrameBytes = 1 << 13;

    private readonly Stream _stream;
    private readonly ClipByteReader _reader;
    private readonly AdtsLayout _layout;
    private readonly AdtsFrameIndex _index;
    private readonly AacDecoder _decoder;
    private readonly byte[] _frame = new byte[MaxFrameBytes];
    private readonly float[] _pcm;
    private readonly int _channels;
    private readonly int _blockFrames;
    private readonly int _fixed;
    private AacDecoder? _measure;

    private readonly int[] _starts = new int[4];
    private readonly int[] _ends = new int[4];

    private AdtsHeader _header;
    private bool _written;
    private int _frameLength;
    private bool _frameRead;
    private long _nextOffset;
    private int _sub;
    private int _blocksInFrame;
    private int _blockStart;
    private long _nextBlock;
    private bool _ended;

    private int _pcmStart;
    private int _pcmCount;
    private long _position;

    public AdtsClipDecoder(Stream stream, AdtsLayout layout)
    {
        _stream = stream;
        _layout = layout;
        _index = layout.Index;
        _fixed = _index.First.Fixed;
        _channels = layout.Channels;
        _blockFrames = layout.Config.FrameLength;
        _decoder = new AacDecoder(layout.Config);
        _reader = new ClipByteReader(stream, 1 << 15);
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
        _sub = _blocksInFrame = 0;
        if (frame >= _layout.Frames)
        {
            _ended = true;
            return;
        }
        long block = frame / _blockFrames;
        int within = (int)(frame - block * _blockFrames);
        long first = Locate(Math.Max(0, block - 1), out _nextOffset);
        _nextBlock = first;
        _ended = false;
        while (_nextBlock < block)
        {
            if (!Decode())
                return;
        }
        if (!Decode())
            return;
        _pcmStart = within * _channels;
        _pcmCount -= within * _channels;
    }

    // the offset of the frame holding a block, and the block it starts with
    private long Locate(long block, out long offset)
    {
        _index.Entry(block, out offset, out long first);
        long at = offset;
        while (AdtsFrameIndex.Next(_reader, ref at, _fixed, true, out var header))
        {
            if (first + header.Blocks > block)
            {
                offset = at;
                return first;
            }
            first += header.Blocks;
            at += header.FrameLength;
        }
        return first;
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

    // the next block into the pending output or silence of its length, false past the last frame
    private bool Decode()
    {
        if (_sub >= _blocksInFrame && !Load())
            return false;
        int frames = 0;
        int start = _written ? _starts[_sub] : _blockStart;
        // a frame of one block keeps its check word in the header, one of several after each block
        bool checks = _header.Protected && _blocksInFrame > 1;
        int end = _written ? _ends[_sub] : _frameLength - (checks ? 2 : 0);
        if (!_written && _sub + 1 < _blocksInFrame && _frameRead && start >= _header.HeaderBytes && start < end)
            end = Measure(start, end);
        if (_frameRead && start >= _header.HeaderBytes && start < end)
        {
            try
            {
                frames = _decoder.Decode(_frame.AsSpan(start, end - start), _pcm);
            }
            catch (Exception ex) when (ex is InvalidDataException or EndOfStreamException or IndexOutOfRangeException or ArgumentException)
            {
                frames = 0;
            }
        }
        if (frames == _blockFrames)
        {
            _blockStart = start + _decoder.LastBlockBytes + (checks ? 2 : 0);
        }
        else
        {
            _pcm.AsSpan().Clear();
            _decoder.Reset();
            _blockStart = -1;
        }
        _sub++;
        _nextBlock++;
        _pcmStart = 0;
        _pcmCount = _pcm.Length;
        return true;
    }

    // where a block that is not its frame's last ends, -1 when it can't be read
    private int Measure(int start, int end)
    {
        var measure = _measure ??= new AacDecoder(_layout.Config);
        try
        {
            measure.Decode(_frame.AsSpan(start, end - start), _pcm);
            return start + measure.LastBlockBytes;
        }
        catch (Exception ex) when (ex is InvalidDataException or EndOfStreamException or IndexOutOfRangeException or ArgumentException)
        {
            return -1;
        }
    }

    private bool Load()
    {
        if (_ended)
            return false;
        long at = _nextOffset;
        if (!AdtsFrameIndex.Next(_reader, ref at, _fixed, true, out var header))
        {
            _ended = true;
            return false;
        }
        _header = header;
        _frameLength = Math.Min(header.FrameLength, MaxFrameBytes);
        _frameRead = _reader.ReadAt(at, _frame.AsSpan(0, _frameLength)) == _frameLength;
        _nextOffset = at + header.FrameLength;
        _sub = 0;
        _blocksInFrame = header.Blocks;
        _blockStart = header.HeaderBytes;
        _written = _frameRead && header.Protected && header.Blocks > 1 && ReadPositions();
        return true;
    }

    // each blocks bytes from the headers position list, counted from the first block with each block followed by its
    // check word, when the list is in order and inside the frame
    private bool ReadPositions()
    {
        int blocks = _header.Blocks;
        int first = _header.HeaderBytes;
        _starts[0] = first;
        for (int i = 1; i < blocks; i++)
        {
            int at = AdtsHeader.Length + 2 * (i - 1);
            _starts[i] = first + (_frame[at] << 8 | _frame[at + 1]);
        }
        for (int i = 0; i < blocks; i++)
        {
            _ends[i] = (i + 1 < blocks ? _starts[i + 1] : _frameLength) - 2;
            if (_ends[i] <= _starts[i] || _ends[i] > _frameLength - 2 || (i > 0 && _starts[i] <= _starts[i - 1]))
                return false;
        }
        return true;
    }

    public override void Dispose() => _stream.Dispose();
}
