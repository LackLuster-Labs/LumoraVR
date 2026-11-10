// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.IO;

namespace Lumora.Audio;

// PCM read by offset, seek = byte position, a read only converts what it reads
internal sealed class WavClipDecoder : ClipDecoder
{
    private readonly Stream _stream;
    private readonly WavLayout _layout;
    private byte[] _bytes = new byte[16384];
    private long _position;

    public WavClipDecoder(Stream stream, WavLayout layout)
    {
        _stream = stream;
        _layout = layout;
    }

    public override long Position => _position;

    public override void Seek(long frame) => _position = Math.Clamp(frame, 0, _layout.Frames);

    public override int Read(Span<float> interleaved)
    {
        int channels = _layout.Channels;
        int width = _layout.Bits / 8;
        int frames = (int)Math.Min(interleaved.Length / channels, _layout.Frames - _position);
        if (frames <= 0)
            return 0;
        int need = frames * channels * width;
        if (_bytes.Length < need)
            _bytes = new byte[need];
        _stream.Position = _layout.DataOffset + _position * _layout.BlockAlign;
        int got = 0;
        while (got < need)
        {
            int read = _stream.Read(_bytes, got, need - got);
            if (read <= 0)
                break;
            got += read;
        }
        frames = got / (channels * width);
        int count = frames * channels;
        var raw = _bytes.AsSpan(0, count * width);
        if (_layout.IsFloat)
        {
            for (int i = 0; i < count; i++)
                interleaved[i] = BitConverter.Int32BitsToSingle(raw[4 * i] | raw[4 * i + 1] << 8 | raw[4 * i + 2] << 16 | raw[4 * i + 3] << 24);
        }
        else
        {
            switch (width)
            {
                case 1:
                    for (int i = 0; i < count; i++)
                        interleaved[i] = (raw[i] - 128) * (1f / 128f);
                    break;
                case 2:
                    for (int i = 0; i < count; i++)
                        interleaved[i] = (short)(raw[2 * i] | raw[2 * i + 1] << 8) * (1f / 32768f);
                    break;
                case 3:
                    for (int i = 0; i < count; i++)
                    {
                        int value = raw[3 * i] | raw[3 * i + 1] << 8 | raw[3 * i + 2] << 16;
                        if ((value & 0x800000) != 0)
                            value |= unchecked((int)0xFF000000);
                        interleaved[i] = value * (1f / 8388608f);
                    }
                    break;
                default:
                    for (int i = 0; i < count; i++)
                        interleaved[i] = (raw[4 * i] | raw[4 * i + 1] << 8 | raw[4 * i + 2] << 16 | raw[4 * i + 3] << 24) * (1f / 2147483648f);
                    break;
            }
        }
        _position += frames;
        return frames;
    }

    public override void Dispose() => _stream.Dispose();
}
