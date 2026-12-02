// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;

namespace Lumora.Core.Assets;

// the format's own canonical huffman code over 16 bit symbols, the largest symbol is a run of the last value
// PIZ and the DCT coefficients of DWA both pack with it - xlinka
internal static class ExrHuffman
{
    private const int EncodeBits = 16;
    private const int DecodeBits = 14;
    private const int EncodeSize = (1 << EncodeBits) + 1;
    private const int DecodeSize = 1 << DecodeBits;
    private const int DecodeMask = DecodeSize - 1;
    private const int ShortZeroRun = 59;
    private const int LongZeroRun = 63;
    private const int ShortestLongRun = 2 + LongZeroRun - ShortZeroRun;

    public static void Decode(ReadOnlySpan<byte> packed, Span<ushort> raw)
    {
        if (packed.Length < 20)
        {
            if (raw.Length != 0)
                throw new InvalidDataException("huffman block is shorter than its header");
            return;
        }

        int low = BinaryPrimitives.ReadInt32LittleEndian(packed);
        int high = BinaryPrimitives.ReadInt32LittleEndian(packed.Slice(4));
        int bits = BinaryPrimitives.ReadInt32LittleEndian(packed.Slice(12));
        if (low < 0 || low >= EncodeSize || high < 0 || high >= EncodeSize || bits < 0)
            throw new InvalidDataException("huffman table size is out of range");

        int at = 20;
        if (at + ((long)bits + 7) / 8 > packed.Length)
            throw new InvalidDataException("huffman block is cut short");

        var codes = new long[EncodeSize];
        ReadCodeTable(packed, ref at, low, high, codes);
        if (bits > 8L * (packed.Length - at))
            throw new InvalidDataException("huffman bit count runs past the data");

        var table = new Table();
        BuildTable(codes, low, high, table);
        DecodeBitsInto(codes, table, packed.Slice(at), bits, high, raw);
    }

    private sealed class Table
    {
        public readonly byte[] Length = new byte[DecodeSize];
        public readonly int[] Symbol = new int[DecodeSize];
        public readonly List<int>?[] Long = new List<int>?[DecodeSize];
    }

    private static long Bits(int count, ref ulong buffer, ref int held, ReadOnlySpan<byte> data, ref int at)
    {
        while (held < count)
        {
            if (at >= data.Length)
                throw new InvalidDataException("huffman code table runs past the data");
            buffer = buffer << 8 | data[at++];
            held += 8;
        }
        held -= count;
        return (long)(buffer >> held) & ((1L << count) - 1);
    }

    private static void ReadCodeTable(ReadOnlySpan<byte> data, ref int at, int low, int high, long[] codes)
    {
        ulong buffer = 0;
        int held = 0;
        for (int i = low; i <= high; i++)
        {
            long length = codes[i] = Bits(6, ref buffer, ref held, data, ref at);
            if (length == LongZeroRun)
            {
                int run = (int)Bits(8, ref buffer, ref held, data, ref at) + ShortestLongRun;
                if (i + run > high + 1)
                    throw new InvalidDataException("huffman zero run runs past the table");
                while (run-- > 0)
                    codes[i++] = 0;
                i--;
            }
            else if (length >= ShortZeroRun)
            {
                int run = (int)length - ShortZeroRun + 2;
                if (i + run > high + 1)
                    throw new InvalidDataException("huffman zero run runs past the table");
                while (run-- > 0)
                    codes[i++] = 0;
                i--;
            }
        }
        Canonical(codes);
    }

    // each length gets consecutive codes, longer lengths first, so only the lengths are stored
    private static void Canonical(long[] codes)
    {
        var count = new long[59];
        foreach (long length in codes)
            count[length]++;
        long code = 0;
        for (int i = 58; i > 0; i--)
        {
            long next = (code + count[i]) >> 1;
            count[i] = code;
            code = next;
        }
        for (int i = 0; i < codes.Length; i++)
        {
            int length = (int)codes[i];
            if (length > 0)
                codes[i] = (long)(uint)length | count[length]++ << 6;
        }
    }

    private static void BuildTable(long[] codes, int low, int high, Table table)
    {
        for (int i = low; i <= high; i++)
        {
            long code = codes[i] >> 6;
            int length = (int)(codes[i] & 63);
            if (code >> length != 0)
                throw new InvalidDataException("huffman code is longer than its length");
            if (length > DecodeBits)
            {
                int slot = (int)(code >> (length - DecodeBits));
                if (table.Length[slot] != 0)
                    throw new InvalidDataException("huffman table entry is taken twice");
                (table.Long[slot] ??= new List<int>(2)).Add(i);
            }
            else if (length != 0)
            {
                int slot = (int)(code << (DecodeBits - length));
                for (int n = 1 << (DecodeBits - length); n > 0; n--, slot++)
                {
                    if (table.Length[slot] != 0 || table.Long[slot] != null)
                        throw new InvalidDataException("huffman table entry is taken twice");
                    table.Length[slot] = (byte)length;
                    table.Symbol[slot] = i;
                }
            }
        }
    }

    private static void Emit(int symbol, int runSymbol, ref ulong buffer, ref int held, ReadOnlySpan<byte> data, ref int at,
        Span<ushort> output, ref int written)
    {
        if (symbol == runSymbol)
        {
            if (held < 8)
            {
                if (at >= data.Length)
                    throw new InvalidDataException("huffman run is cut short");
                buffer = buffer << 8 | data[at++];
                held += 8;
            }
            held -= 8;
            int repeat = (byte)(buffer >> held);
            if (written + repeat > output.Length)
                throw new InvalidDataException("huffman data makes more values than expected");
            if (written < 1)
                throw new InvalidDataException("huffman run has nothing to repeat");
            ushort value = output[written - 1];
            while (repeat-- > 0)
                output[written++] = value;
        }
        else if (written < output.Length)
        {
            output[written++] = (ushort)symbol;
        }
        else
        {
            throw new InvalidDataException("huffman data makes more values than expected");
        }
    }

    private static void DecodeBitsInto(long[] codes, Table table, ReadOnlySpan<byte> data, int bits, int runSymbol, Span<ushort> output)
    {
        ulong buffer = 0;
        int held = 0;
        int at = 0;
        int end = (int)(((long)bits + 7) / 8);
        int written = 0;

        while (at < end)
        {
            buffer = buffer << 8 | data[at++];
            held += 8;
            while (held >= DecodeBits)
            {
                int slot = (int)(buffer >> (held - DecodeBits)) & DecodeMask;
                int length = table.Length[slot];
                if (length != 0)
                {
                    held -= length;
                    Emit(table.Symbol[slot], runSymbol, ref buffer, ref held, data, ref at, output, ref written);
                    continue;
                }
                var candidates = table.Long[slot] ?? throw new InvalidDataException("huffman data holds an unknown code");
                bool found = false;
                foreach (int symbol in candidates)
                {
                    int l = (int)(codes[symbol] & 63);
                    while (held < l && at < end)
                    {
                        buffer = buffer << 8 | data[at++];
                        held += 8;
                    }
                    if (held >= l && codes[symbol] >> 6 == (long)((buffer >> (held - l)) & ((1UL << l) - 1)))
                    {
                        held -= l;
                        Emit(symbol, runSymbol, ref buffer, ref held, data, ref at, output, ref written);
                        found = true;
                        break;
                    }
                }
                if (!found)
                    throw new InvalidDataException("huffman data holds an unknown code");
            }
        }

        int pad = (8 - bits) & 7;
        buffer >>= pad;
        held -= pad;
        while (held > 0)
        {
            int slot = (int)(buffer << (DecodeBits - held)) & DecodeMask;
            int length = table.Length[slot];
            if (length == 0)
                throw new InvalidDataException("huffman data ends in an unknown code");
            held -= length;
            Emit(table.Symbol[slot], runSymbol, ref buffer, ref held, data, ref at, output, ref written);
        }

        if (written != output.Length)
            throw new InvalidDataException("huffman data makes fewer values than expected");
    }
}
