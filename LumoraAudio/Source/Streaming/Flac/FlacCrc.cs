// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;

namespace Lumora.Audio;

// RFC 9639 checks, both MSB first from zero. CRC-8 is x^8 + x^2 + x + 1 over a frame header, CRC-16 is x^16 + x^15 +
// x^2 + 1 over a whole frame
// every frame gets checked as it plays so CRC-16 does eight bytes a step
internal static class FlacCrc
{
    private static readonly byte[] Table8 = BuildTable8();

    // eight tables of 256, a byte followed by 0 to 7 zero bytes
    private static readonly ushort[] Table16 = BuildTable16();

    public static byte Crc8(ReadOnlySpan<byte> data)
    {
        var table = Table8;
        int crc = 0;
        for (int i = 0; i < data.Length; i++)
            crc = table[crc ^ data[i]];
        return (byte)crc;
    }

    public static ushort Crc16(ReadOnlySpan<byte> data)
    {
        var t = Table16;
        int crc = 0;
        int i = 0;
        for (; i + 8 <= data.Length; i += 8)
        {
            crc = t[7 * 256 + (data[i] ^ (crc >> 8))] ^ t[6 * 256 + (data[i + 1] ^ (crc & 0xFF))]
                ^ t[5 * 256 + data[i + 2]] ^ t[4 * 256 + data[i + 3]] ^ t[3 * 256 + data[i + 4]]
                ^ t[2 * 256 + data[i + 5]] ^ t[256 + data[i + 6]] ^ t[data[i + 7]];
        }
        for (; i < data.Length; i++)
            crc = ((crc << 8) & 0xFFFF) ^ t[(crc >> 8) ^ data[i]];
        return (ushort)crc;
    }

    private static byte[] BuildTable8()
    {
        var table = new byte[256];
        for (int i = 0; i < 256; i++)
        {
            int crc = i;
            for (int bit = 0; bit < 8; bit++)
                crc = (crc & 0x80) != 0 ? (crc << 1) ^ 0x07 : crc << 1;
            table[i] = (byte)crc;
        }
        return table;
    }

    private static ushort[] BuildTable16()
    {
        var table = new ushort[8 * 256];
        for (int i = 0; i < 256; i++)
        {
            int crc = i << 8;
            for (int bit = 0; bit < 8; bit++)
                crc = (crc & 0x8000) != 0 ? (crc << 1) ^ 0x8005 : crc << 1;
            table[i] = (ushort)crc;
        }
        for (int k = 1; k < 8; k++)
        {
            for (int i = 0; i < 256; i++)
            {
                int previous = table[(k - 1) * 256 + i];
                table[k * 256 + i] = (ushort)(((previous << 8) & 0xFFFF) ^ table[previous >> 8]);
            }
        }
        return table;
    }
}
