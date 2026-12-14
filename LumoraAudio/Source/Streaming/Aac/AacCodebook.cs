// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Runtime.CompilerServices;

namespace Lumora.Audio;

// Huffman codebook as a two level lookup, the first bits pick a word outright or a second table for the few longer
// ones
// entry packs (symbol << 5) | length, a link has the sign bit set and packs (offset << 5) | its table width
// a spectral book also holds the tuple per index, unpacked in the index order of ISO/IEC 14496-3 4.6.3.3
internal sealed class AacCodebook
{
    private readonly int[] _table;
    private readonly int _primary;
    private readonly int _longest;

    public static readonly AacCodebook Scalefactor = new(AacHuffmanTables.ScalefactorCodes, AacHuffmanTables.ScalefactorLengths, 9, 0, 0, false);

    // indexed by codebook number, 1 to 11
    public static readonly AacCodebook[] Spectral =
    {
        null!,
        Book(AacHuffmanTables.Book1Codes, AacHuffmanTables.Book1Lengths, 4, 1, false),
        Book(AacHuffmanTables.Book2Codes, AacHuffmanTables.Book2Lengths, 4, 1, false),
        Book(AacHuffmanTables.Book3Codes, AacHuffmanTables.Book3Lengths, 4, 2, true),
        Book(AacHuffmanTables.Book4Codes, AacHuffmanTables.Book4Lengths, 4, 2, true),
        Book(AacHuffmanTables.Book5Codes, AacHuffmanTables.Book5Lengths, 2, 4, false),
        Book(AacHuffmanTables.Book6Codes, AacHuffmanTables.Book6Lengths, 2, 4, false),
        Book(AacHuffmanTables.Book7Codes, AacHuffmanTables.Book7Lengths, 2, 7, true),
        Book(AacHuffmanTables.Book8Codes, AacHuffmanTables.Book8Lengths, 2, 7, true),
        Book(AacHuffmanTables.Book9Codes, AacHuffmanTables.Book9Lengths, 2, 12, true),
        Book(AacHuffmanTables.Book10Codes, AacHuffmanTables.Book10Lengths, 2, 12, true),
        Book(AacHuffmanTables.Book11Codes, AacHuffmanTables.Book11Lengths, 2, 16, true),
    };

    private AacCodebook(uint[] codes, byte[] lengths, int primary, int dimension, int largest, bool unsigned)
    {
        Dimension = dimension;
        Unsigned = unsigned;
        int longest = 0;
        foreach (byte length in lengths)
            longest = Math.Max(longest, length);
        _longest = longest;
        _primary = Math.Min(primary, longest);
        _table = Build(codes, lengths, _primary);
        Values = dimension == 0 ? Array.Empty<sbyte>() : Unpack(codes.Length, dimension, largest, unsigned);
    }

    // values a word stands for, 4 or 2, 0 for the scalefactor book
    public int Dimension { get; }

    // magnitudes only, a sign bit follows each one that is not zero
    public bool Unsigned { get; }

    // Dimension values per symbol
    public sbyte[] Values { get; }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public int Decode(ref ClipBits bits)
    {
        uint peek = bits.Peek(_longest);
        int entry = _table[(int)(peek >> (_longest - _primary))];
        if (entry < 0)
        {
            int width = entry & 31;
            int offset = (entry & 0x7FFFFFFF) >> 5;
            entry = _table[offset + (int)((peek >> (_longest - _primary - width)) & ((1u << width) - 1))];
        }
        bits.Skip(entry & 31);
        return entry >> 5;
    }

    private static AacCodebook Book(ushort[] codes, byte[] lengths, int dimension, int largest, bool unsigned)
    {
        var wide = new uint[codes.Length];
        for (int i = 0; i < codes.Length; i++)
            wide[i] = codes[i];
        return new AacCodebook(wide, lengths, 10, dimension, largest, unsigned);
    }

    private static int[] Build(uint[] codes, byte[] lengths, int primary)
    {
        int size = 1 << primary;
        var widths = new int[size];
        for (int i = 0; i < codes.Length; i++)
        {
            int length = lengths[i];
            if (length > primary)
            {
                int prefix = (int)(codes[i] >> (length - primary));
                widths[prefix] = Math.Max(widths[prefix], length - primary);
            }
        }
        int total = size;
        var offsets = new int[size];
        for (int p = 0; p < size; p++)
        {
            if (widths[p] > 0)
            {
                offsets[p] = total;
                total += 1 << widths[p];
            }
        }
        var table = new int[total];
        for (int p = 0; p < size; p++)
        {
            if (widths[p] > 0)
                table[p] = int.MinValue | (offsets[p] << 5) | widths[p];
        }
        for (int i = 0; i < codes.Length; i++)
        {
            int length = lengths[i];
            uint code = codes[i];
            int leaf = (i << 5) | length;
            if (length <= primary)
            {
                int first = (int)(code << (primary - length));
                int count = 1 << (primary - length);
                for (int k = 0; k < count; k++)
                    table[first + k] = leaf;
            }
            else
            {
                int prefix = (int)(code >> (length - primary));
                int width = widths[prefix];
                int rest = (int)(code & ((1u << (length - primary)) - 1));
                int first = offsets[prefix] + (rest << (width - (length - primary)));
                int count = 1 << (width - (length - primary));
                for (int k = 0; k < count; k++)
                    table[first + k] = leaf;
            }
        }
        foreach (int entry in table)
        {
            if (entry == 0)
                throw new InvalidOperationException("an AAC codebook is not a complete prefix code");
        }
        return table;
    }

    private static sbyte[] Unpack(int symbols, int dimension, int largest, bool unsigned)
    {
        int mod = unsigned ? largest + 1 : 2 * largest + 1;
        int off = unsigned ? 0 : largest;
        var values = new sbyte[symbols * dimension];
        for (int i = 0; i < symbols; i++)
        {
            int index = i;
            for (int d = dimension - 1; d >= 0; d--)
            {
                values[i * dimension + d] = (sbyte)(index % mod - off);
                index /= mod;
            }
        }
        return values;
    }
}
