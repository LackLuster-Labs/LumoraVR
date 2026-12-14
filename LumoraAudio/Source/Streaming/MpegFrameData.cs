// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.IO;
using NLayer;

namespace Lumora.Audio;

// one frame's bytes incl header, the decoder reads bits from just past the header and check word
// reused for every frame a reader decodes
internal sealed class MpegFrameData : IMpegFrame
{
    private readonly byte[] _bytes = new byte[8192];
    private MpegFrameHeader _header;
    private int _length;
    private int _offset;
    private ulong _bucket;
    private int _held;

    public byte[] Buffer => _bytes;

    public void Load(MpegFrameHeader header, int length)
    {
        _header = header;
        _length = length;
        Reset();
    }

    public int SampleRate => _header.SampleRate;
    public int SampleRateIndex => _header.SampleRateIndex;
    public int FrameLength => _length;
    public int BitRate => _header.BitRate;
    public MpegVersion Version => _header.Version;
    public MpegLayer Layer => _header.Layer;
    public MpegChannelMode ChannelMode => _header.ChannelMode;
    public int ChannelModeExtension => _header.ChannelModeExtension;
    public int SampleCount => _header.SampleCount;
    public int BitRateIndex => _header.BitRateIndex;
    public bool IsCopyrighted => _header.IsCopyrighted;
    public bool HasCrc => _header.HasCrc;
    public bool IsCorrupted => false;

    public void Reset()
    {
        _offset = 4 + (_header.HasCrc ? 2 : 0);
        _bucket = 0;
        _held = 0;
    }

    public int ReadBits(int bitCount)
    {
        if (bitCount < 1 || bitCount > 32)
            throw new ArgumentOutOfRangeException(nameof(bitCount));
        while (_held < bitCount)
        {
            if (_offset >= _length)
                throw new EndOfStreamException();
            _bucket = (_bucket << 8) | _bytes[_offset++];
            _held += 8;
        }
        int value = (int)((long)(_bucket >> (_held - bitCount)) & ((1L << bitCount) - 1));
        _held -= bitCount;
        return value;
    }
}
