// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Buffers.Binary;
using System.IO;

namespace Lumora.Audio;

// read by offset like WAV, seek = byte position, a read only converts what it reads
// integers are left justified in whole bytes so dividing by the full byte width equals dividing by the samples own width
internal sealed class AiffClipDecoder : ClipDecoder
{
    private readonly Stream _stream;
    private readonly AiffLayout _layout;
    private byte[] _bytes = new byte[16384];
    private long _position;

    public AiffClipDecoder(Stream stream, AiffLayout layout)
    {
        _stream = stream;
        _layout = layout;
    }

    public override long Position => _position;

    public override void Seek(long frame) => _position = Math.Clamp(frame, 0, _layout.Frames);

    public override int Read(Span<float> interleaved)
    {
        int channels = _layout.Channels;
        int width = _layout.Width;
        int frames = (int)Math.Min(interleaved.Length / channels, _layout.Frames - _position);
        if (frames <= 0)
            return 0;
        int need = frames * _layout.BlockAlign;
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
        frames = got / _layout.BlockAlign;
        int count = frames * channels;
        var raw = _bytes.AsSpan(0, count * width);
        var into = interleaved[..count];
        switch (_layout.Encoding)
        {
            case AiffEncoding.Float32:
                for (int i = 0; i < count; i++)
                    into[i] = BitConverter.Int32BitsToSingle(BinaryPrimitives.ReadInt32BigEndian(raw.Slice(4 * i)));
                break;
            case AiffEncoding.Float64:
                for (int i = 0; i < count; i++)
                    into[i] = (float)BitConverter.Int64BitsToDouble(BinaryPrimitives.ReadInt64BigEndian(raw.Slice(8 * i)));
                break;
            case AiffEncoding.Unsigned8:
                for (int i = 0; i < count; i++)
                    into[i] = (raw[i] - 128) * (1f / 128f);
                break;
            case AiffEncoding.BigInteger:
                Integers(raw, into, width, true);
                break;
            default:
                Integers(raw, into, width, false);
                break;
        }
        _position += frames;
        return frames;
    }

    public override void Dispose() => _stream.Dispose();

    private static void Integers(ReadOnlySpan<byte> raw, Span<float> into, int width, bool big)
    {
        switch (width)
        {
            case 1:
                for (int i = 0; i < into.Length; i++)
                    into[i] = (sbyte)raw[i] * (1f / 128f);
                break;
            case 2:
                if (big)
                {
                    for (int i = 0; i < into.Length; i++)
                        into[i] = (short)(raw[2 * i] << 8 | raw[2 * i + 1]) * (1f / 32768f);
                }
                else
                {
                    for (int i = 0; i < into.Length; i++)
                        into[i] = (short)(raw[2 * i] | raw[2 * i + 1] << 8) * (1f / 32768f);
                }
                break;
            case 3:
                if (big)
                {
                    for (int i = 0; i < into.Length; i++)
                        into[i] = ((raw[3 * i] << 24 | raw[3 * i + 1] << 16 | raw[3 * i + 2] << 8) >> 8) * (1f / 8388608f);
                }
                else
                {
                    for (int i = 0; i < into.Length; i++)
                        into[i] = ((raw[3 * i + 2] << 24 | raw[3 * i + 1] << 16 | raw[3 * i] << 8) >> 8) * (1f / 8388608f);
                }
                break;
            default:
                if (big)
                {
                    for (int i = 0; i < into.Length; i++)
                        into[i] = BinaryPrimitives.ReadInt32BigEndian(raw.Slice(4 * i)) * (1f / 2147483648f);
                }
                else
                {
                    for (int i = 0; i < into.Length; i++)
                        into[i] = BinaryPrimitives.ReadInt32LittleEndian(raw.Slice(4 * i)) * (1f / 2147483648f);
                }
                break;
        }
    }
}
