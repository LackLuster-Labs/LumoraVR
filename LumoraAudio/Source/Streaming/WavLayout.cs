// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;

namespace Lumora.Audio;

// sample location and format from the chunk list, walked by seeking, so any length file is described from a few hundred bytes
internal readonly struct WavLayout
{
    private const ushort FormatPcm = 1;
    private const ushort FormatFloat = 3;
    private const ushort FormatExtensible = 0xFFFE;

    public readonly int Channels;
    // the speakers of an EXTENSIBLE file, 0 when it names none
    public readonly uint ChannelMask;
    public readonly int SampleRate;
    public readonly int Bits;
    public readonly bool IsFloat;
    public readonly long DataOffset;
    public readonly long Frames;

    private WavLayout(int channels, uint channelMask, int sampleRate, int bits, bool isFloat, long dataOffset, long frames)
    {
        Channels = channels;
        ChannelMask = channelMask;
        SampleRate = sampleRate;
        Bits = bits;
        IsFloat = isFloat;
        DataOffset = dataOffset;
        Frames = frames;
    }

    public int BlockAlign => Channels * (Bits / 8);

    public static bool TryRead(ClipByteReader reader, out WavLayout layout, out string? error)
    {
        layout = default;
        error = null;
        Span<byte> head = stackalloc byte[12];
        if (reader.ReadAt(0, head) != 12 || !head[..4].SequenceEqual("RIFF"u8) || !head[8..12].SequenceEqual("WAVE"u8))
        {
            error = "this is not a WAV file.";
            return false;
        }

        Span<byte> chunk = stackalloc byte[8];
        Span<byte> format = stackalloc byte[40];
        ushort tag = 0;
        uint mask = 0;
        int channels = 0, rate = 0, bits = 0;
        bool haveFormat = false;
        long dataOffset = -1, dataLength = 0;
        long position = 12;
        long length = reader.Length;
        for (int guard = 0; guard < 100000 && position + 8 <= length; guard++)
        {
            reader.ReadAt(position, chunk);
            long size = chunk[4] | (long)chunk[5] << 8 | (long)chunk[6] << 16 | (long)chunk[7] << 24;
            long body = position + 8;
            // a streamed or cut-off writer leaves a bollocks size past the end, often 0xFFFFFFFF, so what is there plays
            if (size > length - body)
                size = length - body;

            if (chunk[..4].SequenceEqual("fmt "u8) && size >= 16)
            {
                int got = reader.ReadAt(body, format[..(int)Math.Min(size, 40)]);
                tag = (ushort)(format[0] | format[1] << 8);
                channels = format[2] | format[3] << 8;
                rate = format[4] | format[5] << 8 | format[6] << 16 | format[7] << 24;
                bits = format[14] | format[15] << 8;
                haveFormat = true;
                if (tag == FormatExtensible && got >= 26)
                {
                    mask = (uint)(format[20] | format[21] << 8 | format[22] << 16 | format[23] << 24);
                    tag = (ushort)(format[24] | format[25] << 8);
                }
            }
            else if (chunk[..4].SequenceEqual("data"u8))
            {
                dataOffset = body;
                dataLength = size;
            }

            long advance = 8 + size + (size & 1);
            if (advance <= 0)
                break;
            position += advance;
        }

        if (!haveFormat)
        {
            error = "this WAV has no format chunk.";
            return false;
        }
        if (dataOffset < 0 || dataLength <= 0)
        {
            error = "this WAV has no audio in it.";
            return false;
        }
        if (channels <= 0 || channels > 64)
        {
            error = $"this WAV claims {channels} channels, which is not a sound.";
            return false;
        }
        if (rate <= 0 || rate > 768000)
        {
            error = $"this WAV claims a sample rate of {rate} Hz, which is not a sound.";
            return false;
        }
        bool isFloat = tag == FormatFloat;
        if (tag != FormatPcm && !isFloat)
        {
            error = $"this WAV holds compressed audio (format 0x{tag:X4}); only plain PCM and float WAV files can be read.";
            return false;
        }
        if (isFloat && bits != 32)
        {
            error = $"this WAV is {bits} bit float, and only 32 bit float is supported.";
            return false;
        }
        if (!isFloat && bits != 8 && bits != 16 && bits != 24 && bits != 32)
        {
            error = $"this WAV is {bits} bit, and only 8, 16, 24 and 32 bit PCM can be read.";
            return false;
        }

        long frames = dataLength / (channels * (bits / 8));
        if (frames <= 0)
        {
            error = "this WAV has no audio in it.";
            return false;
        }
        layout = new WavLayout(channels, mask, rate, bits, isFloat, dataOffset, frames);
        return true;
    }
}
