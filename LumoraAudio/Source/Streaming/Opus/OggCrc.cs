// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;

namespace Lumora.Audio;

// the page checksum of RFC 3533, polynomial 0x04C11DB7 most significant bit first, no reflection, no final xor, taken
// over the whole page with its own checksum field read as zero
internal static class OggCrc
{
    private const int FieldAt = 22;

    private static readonly uint[] Table = Build();

    public static bool Matches(ReadOnlySpan<byte> page)
    {
        if (page.Length < 27)
            return false;
        uint stored = (uint)(page[FieldAt] | page[FieldAt + 1] << 8 | page[FieldAt + 2] << 16 | page[FieldAt + 3] << 24);
        uint crc = Update(0, page[..FieldAt]);
        crc = Update(crc, "\0\0\0\0"u8);
        crc = Update(crc, page[(FieldAt + 4)..]);
        return crc == stored;
    }

    // for a page being written, its checksum field still zero -xlinka
    public static uint Compute(ReadOnlySpan<byte> page) => Update(0, page);

    private static uint Update(uint crc, ReadOnlySpan<byte> data)
    {
        var table = Table;
        for (int i = 0; i < data.Length; i++)
            crc = crc << 8 ^ table[(crc >> 24 ^ data[i]) & 0xFF];
        return crc;
    }

    private static uint[] Build()
    {
        var table = new uint[256];
        for (uint i = 0; i < 256; i++)
        {
            uint r = i << 24;
            for (int b = 0; b < 8; b++)
                r = (r & 0x80000000) != 0 ? r << 1 ^ 0x04C11DB7 : r << 1;
            table[i] = r;
        }
        return table;
    }
}
