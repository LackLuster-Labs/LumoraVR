// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;

namespace Lumora.Audio;

// frame header per RFC 9639 9.1, what it codes itself plus what it takes from STREAMINFO
internal readonly struct FlacFrameHeader
{
    public const int MaxLength = 16;

    public readonly int BlockSize;
    public readonly int SampleRate;
    public readonly int Channels;
    // 0 to 7 independent channels, 8 left and side, 9 side and right, 10 mid and side
    public readonly int Assignment;
    public readonly int Bits;
    public readonly bool Variable;
    // a fixed block stream's frame number, a variable one's first sample number
    public readonly long Number;
    // bytes, the CRC-8 counted
    public readonly int Length;

    private FlacFrameHeader(int blockSize, int sampleRate, int channels, int assignment, int bits, bool variable, long number, int length)
    {
        BlockSize = blockSize;
        SampleRate = sampleRate;
        Channels = channels;
        Assignment = assignment;
        Bits = bits;
        Variable = variable;
        Number = number;
        Length = length;
    }

    // the channel coded one bit wider, -1 for none
    public int SideChannel => Assignment switch
    {
        8 => 1,
        9 => 0,
        10 => 1,
        _ => -1,
    };

    // a header found by its sync code alone has to agree with the stream as well as with its CRC-8
    public bool Fits(in FlacStreamInfo info)
        => Channels == info.Channels && Bits == info.Bits && SampleRate == info.SampleRate && BlockSize <= 65535;

    public static bool TryParse(ReadOnlySpan<byte> data, in FlacStreamInfo info, out FlacFrameHeader header)
    {
        header = default;
        if (data.Length < 6 || data[0] != 0xFF || (data[1] & 0xFE) != 0xF8)
            return false;
        bool variable = (data[1] & 1) != 0;
        int blockCode = data[2] >> 4;
        int rateCode = data[2] & 0xF;
        int assignment = data[3] >> 4;
        int sizeCode = (data[3] >> 1) & 7;
        if (blockCode == 0 || rateCode == 15 || assignment > 10 || sizeCode == 3 || (data[3] & 1) != 0)
            return false;

        // the coded number uses UTF-8's lead and continuation bytes of all things, up to 31 bits for a frame number,
        // 36 for a sample
        int at = 4;
        int lead = data[at++];
        int extra;
        long number;
        if (lead < 0x80)
        {
            number = lead;
            extra = 0;
        }
        else if (lead >= 0xC0 && lead < 0xE0)
        {
            number = lead & 0x1F;
            extra = 1;
        }
        else if (lead >= 0xE0 && lead < 0xF0)
        {
            number = lead & 0x0F;
            extra = 2;
        }
        else if (lead >= 0xF0 && lead < 0xF8)
        {
            number = lead & 0x07;
            extra = 3;
        }
        else if (lead >= 0xF8 && lead < 0xFC)
        {
            number = lead & 0x03;
            extra = 4;
        }
        else if (lead >= 0xFC && lead < 0xFE)
        {
            number = lead & 0x01;
            extra = 5;
        }
        else if (lead == 0xFE && variable)
        {
            number = 0;
            extra = 6;
        }
        else
        {
            return false;
        }
        if (at + extra > data.Length)
            return false;
        for (int i = 0; i < extra; i++)
        {
            int next = data[at++];
            if ((next & 0xC0) != 0x80)
                return false;
            number = number << 6 | (long)(next & 0x3F);
        }

        int blockSize;
        switch (blockCode)
        {
            case 1:
                blockSize = 192;
                break;
            case <= 5:
                blockSize = 576 << (blockCode - 2);
                break;
            case 6:
                if (at + 1 > data.Length)
                    return false;
                blockSize = data[at++] + 1;
                break;
            case 7:
                if (at + 2 > data.Length)
                    return false;
                blockSize = (data[at] << 8 | data[at + 1]) + 1;
                at += 2;
                break;
            default:
                blockSize = 256 << (blockCode - 8);
                break;
        }

        int rate;
        switch (rateCode)
        {
            case 0:
                rate = info.SampleRate;
                break;
            case 12:
                if (at + 1 > data.Length)
                    return false;
                rate = data[at++] * 1000;
                break;
            case 13:
            case 14:
                if (at + 2 > data.Length)
                    return false;
                rate = (data[at] << 8 | data[at + 1]) * (rateCode == 14 ? 10 : 1);
                at += 2;
                break;
            default:
                rate = CodedRate(rateCode);
                break;
        }

        int bits = sizeCode switch
        {
            0 => info.Bits,
            1 => 8,
            2 => 12,
            4 => 16,
            5 => 20,
            6 => 24,
            _ => 32,
        };

        if (at + 1 > data.Length || FlacCrc.Crc8(data[..at]) != data[at])
            return false;
        header = new FlacFrameHeader(blockSize, rate, assignment < 8 ? assignment + 1 : 2, assignment, bits, variable, number, at + 1);
        return true;
    }

    // RFC 9639 table of sample rate codes 1 to 11
    private static int CodedRate(int code) => code switch
    {
        1 => 88200,
        2 => 176400,
        3 => 192000,
        4 => 8000,
        5 => 16000,
        6 => 22050,
        7 => 24000,
        8 => 32000,
        9 => 44100,
        10 => 48000,
        _ => 96000,
    };
}
