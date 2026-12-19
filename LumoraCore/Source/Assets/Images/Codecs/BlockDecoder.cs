// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Buffers.Binary;

namespace Lumora.Core.Assets;

// 4x4 block formats back to pixels from the first block row, edge blocks cropped, BC6H as half floats - xlinka
public static class BlockDecoder
{
    public enum Kind
    {
        Bc1,
        Bc2,
        Bc3,
        Bc4,
        Bc5,
        Bc6H,
        Bc7,
    }

    public static int BlockBytes(Kind kind) => kind is Kind.Bc1 or Kind.Bc4 ? 8 : 16;

    public static long LevelBytes(Kind kind, int width, int height) => (long)((width + 3) >> 2) * ((height + 3) >> 2) * BlockBytes(kind);

    // RGBA8, null when the data is shorter than one level
    public static byte[]? DecodeRgba8(ReadOnlySpan<byte> blocks, int width, int height, Kind kind)
    {
        if (kind == Kind.Bc6H || width <= 0 || height <= 0 || blocks.Length < LevelBytes(kind, width, height))
            return null;
        var output = new byte[(long)width * height * 4];
        Span<byte> texels = stackalloc byte[64];
        int size = BlockBytes(kind);
        int across = (width + 3) >> 2, down = (height + 3) >> 2;
        for (int by = 0; by < down; by++)
        {
            for (int bx = 0; bx < across; bx++)
            {
                var block = blocks.Slice((by * across + bx) * size, size);
                texels.Clear();
                switch (kind)
                {
                    case Kind.Bc1:
                        Colour(block, texels, true);
                        break;
                    case Kind.Bc2:
                        Colour(block[8..], texels, false);
                        SharpAlpha(block, texels);
                        break;
                    case Kind.Bc3:
                        Colour(block[8..], texels, false);
                        Smooth(block, texels, 3);
                        break;
                    case Kind.Bc4:
                        Smooth(block, texels, 0);
                        Fill(texels, 255, 3);
                        break;
                    case Kind.Bc5:
                        Smooth(block, texels, 0);
                        Smooth(block[8..], texels, 1);
                        Fill(texels, 255, 3);
                        break;
                    case Kind.Bc7:
                        Bc7(block, texels);
                        break;
                }
                Place(texels, output, width, height, bx, by, 4);
            }
        }
        return output;
    }

    // BC6H unsigned as RGBA half floats, alpha 1
    public static byte[]? DecodeBc6H(ReadOnlySpan<byte> blocks, int width, int height, bool signed = false)
    {
        if (width <= 0 || height <= 0 || blocks.Length < LevelBytes(Kind.Bc6H, width, height))
            return null;
        var output = new byte[(long)width * height * 8];
        Span<byte> texels = stackalloc byte[128];
        int across = (width + 3) >> 2, down = (height + 3) >> 2;
        for (int by = 0; by < down; by++)
            for (int bx = 0; bx < across; bx++)
            {
                Bc6H(blocks.Slice((by * across + bx) * 16, 16), texels, signed);
                Place(texels, output, width, height, bx, by, 8);
            }
        return output;
    }

    private static void Place(ReadOnlySpan<byte> texels, byte[] output, int width, int height, int bx, int by, int pixel)
    {
        for (int y = 0; y < 4; y++)
        {
            int row = by * 4 + y;
            if (row >= height)
                break;
            int columns = System.Math.Min(4, width - bx * 4);
            texels.Slice(y * 4 * pixel, columns * pixel).CopyTo(output.AsSpan((int)(((long)row * width + bx * 4) * pixel)));
        }
    }

    private static void Fill(Span<byte> texels, byte value, int channel)
    {
        for (int i = 0; i < 16; i++)
            texels[i * 4 + channel] = value;
    }

    // ---- BC1 to BC5 ----

    private static void Colour(ReadOnlySpan<byte> block, Span<byte> texels, bool punchThrough)
    {
        int c0 = BinaryPrimitives.ReadUInt16LittleEndian(block), c1 = BinaryPrimitives.ReadUInt16LittleEndian(block[2..]);
        Span<byte> palette = stackalloc byte[16];
        Expand(c0, palette[..4]);
        Expand(c1, palette.Slice(4, 4));
        bool four = !punchThrough || c0 > c1;
        for (int ch = 0; ch < 3; ch++)
        {
            int a = palette[ch], b = palette[4 + ch];
            if (four)
            {
                palette[8 + ch] = (byte)((2 * a + b + 1) / 3);
                palette[12 + ch] = (byte)((a + 2 * b + 1) / 3);
            }
            else
            {
                palette[8 + ch] = (byte)((a + b + 1) / 2);
                palette[12 + ch] = 0;
            }
        }
        palette[11] = 255;
        palette[15] = (byte)(four ? 255 : 0);
        uint indices = BinaryPrimitives.ReadUInt32LittleEndian(block[4..]);
        for (int i = 0; i < 16; i++)
        {
            int at = (int)((indices >> (i * 2)) & 3) * 4;
            palette.Slice(at, 4).CopyTo(texels.Slice(i * 4, 4));
        }
    }

    private static void Expand(int c, Span<byte> into)
    {
        int r = (c >> 11) & 31, g = (c >> 5) & 63, b = c & 31;
        into[0] = (byte)((r << 3) | (r >> 2));
        into[1] = (byte)((g << 2) | (g >> 4));
        into[2] = (byte)((b << 3) | (b >> 2));
        into[3] = 255;
    }

    private static void SharpAlpha(ReadOnlySpan<byte> block, Span<byte> texels)
    {
        ulong bits = BinaryPrimitives.ReadUInt64LittleEndian(block);
        for (int i = 0; i < 16; i++)
            texels[i * 4 + 3] = (byte)(((bits >> (i * 4)) & 15) * 17);
    }

    // one channel, two end values and three bit indices, the BC3 alpha and BC4 and BC5 block
    private static void Smooth(ReadOnlySpan<byte> block, Span<byte> texels, int channel)
    {
        int a = block[0], b = block[1];
        Span<byte> values = stackalloc byte[8];
        values[0] = (byte)a;
        values[1] = (byte)b;
        if (a > b)
            for (int i = 1; i < 7; i++)
                values[i + 1] = (byte)(((7 - i) * a + i * b + 3) / 7);
        else
        {
            for (int i = 1; i < 5; i++)
                values[i + 1] = (byte)(((5 - i) * a + i * b + 2) / 5);
            values[6] = 0;
            values[7] = 255;
        }
        ulong bits = 0;
        for (int i = 0; i < 6; i++)
            bits |= (ulong)block[2 + i] << (8 * i);
        for (int i = 0; i < 16; i++)
            texels[i * 4 + channel] = values[(int)((bits >> (i * 3)) & 7)];
    }

    // ---- shared by BC6H and BC7 ----

    private ref struct Bits
    {
        private ulong _low, _high;

        public Bits(ReadOnlySpan<byte> block)
        {
            _low = BinaryPrimitives.ReadUInt64LittleEndian(block);
            _high = BinaryPrimitives.ReadUInt64LittleEndian(block[8..]);
        }

        public int Read(int count)
        {
            if (count == 0)
                return 0;
            ulong mask = (1UL << count) - 1;
            int value = (int)(_low & mask);
            _low = (_low >> count) | ((_high & mask) << (64 - count));
            _high >>= count;
            return value;
        }

        public int ReadReversed(int count)
        {
            int value = Read(count), result = 0;
            for (int i = 0; i < count; i++)
            {
                result = (result << 1) | (value & 1);
                value >>= 1;
            }
            return result;
        }
    }

    private static readonly int[] Weights2 = { 0, 21, 43, 64 };
    private static readonly int[] Weights3 = { 0, 9, 18, 27, 37, 46, 55, 64 };
    private static readonly int[] Weights4 = { 0, 4, 9, 13, 17, 21, 26, 30, 34, 38, 43, 47, 51, 55, 60, 64 };

    private static int[] WeightsOf(int bits) => bits == 2 ? Weights2 : bits == 3 ? Weights3 : Weights4;

    private static int Blend(int a, int b, int weight) => (a * (64 - weight) + b * weight + 32) >> 6;

    private static int SubsetOf(int subsets, int partition, int texel) => subsets switch
    {
        2 => (Subsets2[partition] >> texel) & 1,
        3 => (int)((Subsets3[partition] >> (texel * 2)) & 3),
        _ => 0,
    };

    private static bool IsAnchor(int subsets, int partition, int texel) => texel == 0
        || subsets == 2 && texel == Anchor2[partition]
        || subsets == 3 && (texel == Anchor3First[partition] || texel == Anchor3Second[partition]);

    // ---- BC7 ----

    // subsets, partition, rotation, index selection, colour, alpha, endpoint p, shared p, index, second index bits per mode
    private static readonly byte[,] Bc7Modes =
    {
        { 3, 4, 0, 0, 4, 0, 1, 0, 3, 0 },
        { 2, 6, 0, 0, 6, 0, 0, 1, 3, 0 },
        { 3, 6, 0, 0, 5, 0, 0, 0, 2, 0 },
        { 2, 6, 0, 0, 7, 0, 1, 0, 2, 0 },
        { 1, 0, 2, 1, 5, 6, 0, 0, 2, 3 },
        { 1, 0, 2, 0, 7, 8, 0, 0, 2, 2 },
        { 1, 0, 0, 0, 7, 7, 1, 0, 4, 0 },
        { 2, 6, 0, 0, 5, 5, 1, 0, 2, 0 },
    };

    private static void Bc7(ReadOnlySpan<byte> block, Span<byte> texels)
    {
        var bits = new Bits(block);
        int mode = 0;
        while (mode < 8 && bits.Read(1) == 0)
            mode++;
        if (mode >= 8)
        {
            texels.Clear();
            return;
        }
        int subsets = Bc7Modes[mode, 0];
        int partition = bits.Read(Bc7Modes[mode, 1]);
        int rotation = bits.Read(Bc7Modes[mode, 2]);
        int selection = bits.Read(Bc7Modes[mode, 3]);
        int colourBits = Bc7Modes[mode, 4], alphaBits = Bc7Modes[mode, 5];
        int endpoints = subsets * 2;
        Span<int> ends = stackalloc int[24];
        for (int ch = 0; ch < 3; ch++)
            for (int e = 0; e < endpoints; e++)
                ends[e * 4 + ch] = bits.Read(colourBits);
        for (int e = 0; e < endpoints; e++)
            ends[e * 4 + 3] = alphaBits > 0 ? bits.Read(alphaBits) : 255;
        int pBit = 0;
        if (Bc7Modes[mode, 6] != 0)
        {
            pBit = 1;
            for (int e = 0; e < endpoints; e++)
            {
                int p = bits.Read(1);
                for (int ch = 0; ch < 4; ch++)
                    if (ch < 3 || alphaBits > 0)
                        ends[e * 4 + ch] = (ends[e * 4 + ch] << 1) | p;
            }
        }
        else if (Bc7Modes[mode, 7] != 0)
        {
            pBit = 1;
            for (int s = 0; s < subsets; s++)
            {
                int p = bits.Read(1);
                for (int e = s * 2; e < s * 2 + 2; e++)
                    for (int ch = 0; ch < 3; ch++)
                        ends[e * 4 + ch] = (ends[e * 4 + ch] << 1) | p;
            }
        }
        for (int e = 0; e < endpoints; e++)
        {
            for (int ch = 0; ch < 3; ch++)
                ends[e * 4 + ch] = Widen(ends[e * 4 + ch], colourBits + pBit);
            if (alphaBits > 0)
                ends[e * 4 + 3] = Widen(ends[e * 4 + 3], alphaBits + pBit);
        }

        int indexBits = Bc7Modes[mode, 8], secondBits = Bc7Modes[mode, 9];
        Span<int> first = stackalloc int[16];
        Span<int> second = stackalloc int[16];
        for (int i = 0; i < 16; i++)
            first[i] = bits.Read(IsAnchor(subsets, partition, i) ? indexBits - 1 : indexBits);
        if (secondBits > 0)
            for (int i = 0; i < 16; i++)
                second[i] = bits.Read(i == 0 ? secondBits - 1 : secondBits);

        var colourWeights = WeightsOf(indexBits);
        var alphaWeights = secondBits > 0 ? WeightsOf(secondBits) : colourWeights;
        for (int i = 0; i < 16; i++)
        {
            int s = SubsetOf(subsets, partition, i);
            int e0 = s * 8, e1 = s * 8 + 4;
            int cw, aw;
            if (secondBits == 0)
                cw = aw = colourWeights[first[i]];
            else if (selection == 0)
            {
                cw = colourWeights[first[i]];
                aw = alphaWeights[second[i]];
            }
            else
            {
                cw = alphaWeights[second[i]];
                aw = colourWeights[first[i]];
            }
            int r = Blend(ends[e0], ends[e1], cw), g = Blend(ends[e0 + 1], ends[e1 + 1], cw), b = Blend(ends[e0 + 2], ends[e1 + 2], cw);
            int a = Blend(ends[e0 + 3], ends[e1 + 3], aw);
            switch (rotation)
            {
                case 1: (r, a) = (a, r); break;
                case 2: (g, a) = (a, g); break;
                case 3: (b, a) = (a, b); break;
            }
            texels[i * 4] = (byte)r;
            texels[i * 4 + 1] = (byte)g;
            texels[i * 4 + 2] = (byte)b;
            texels[i * 4 + 3] = (byte)a;
        }
    }

    // to 8 bits with the top bits repeated into the bottom
    private static int Widen(int value, int bits)
    {
        value <<= 8 - bits;
        return value | (value >> bits);
    }

    // ---- BC6H ----

    private static void Bc6H(ReadOnlySpan<byte> block, Span<byte> texels, bool signed)
    {
        var bits = new Bits(block);
        int modeBits = bits.Read(2);
        if (modeBits > 1)
            modeBits |= bits.Read(3) << 2;
        int found = -1;
        for (int i = 0; i < Bc6Modes.Length; i++)
            if (Bc6Modes[i].Bits == modeBits)
                found = i;
        if (found < 0)
        {
            for (int i = 0; i < 16; i++)
            {
                BinaryPrimitives.WriteUInt64LittleEndian(texels.Slice(i * 8), 0);
                BinaryPrimitives.WriteUInt16LittleEndian(texels.Slice(i * 8 + 6), 0x3C00);
            }
            return;
        }
        var (_, mode, reads) = Bc6Modes[found];
        Span<int> e = stackalloc int[13];
        for (int i = 0; i + 3 < reads.Length; i += 4)
        {
            int value = reads[i + 3] != 0 ? bits.ReadReversed(reads[i + 2]) : bits.Read(reads[i + 2]);
            e[reads[i]] |= value << reads[i + 1];
        }
        int partition = e[12];
        bool one = mode >= 10;
        int count = one ? 2 : 4;
        int baseBits = Bc6Bits[0][mode];
        // endpoints w x y z per channel at r 0..3, g 4..7, b 8..11
        for (int ch = 0; ch < 3; ch++)
        {
            int w = ch * 4;
            if (signed)
                e[w] = SignExtend(e[w], baseBits);
            bool delta = mode != 9 && mode != 10;
            for (int i = 1; i < count; i++)
            {
                if (delta || signed)
                    e[w + i] = SignExtend(e[w + i], Bc6Bits[1 + ch][mode]);
                if (delta)
                {
                    e[w + i] = (e[w + i] + e[w]) & ((1 << baseBits) - 1);
                    if (signed)
                        e[w + i] = SignExtend(e[w + i], baseBits);
                }
            }
            for (int i = 0; i < count; i++)
                e[w + i] = Unquantize(e[w + i], baseBits, signed);
        }
        int indexBits = one ? 4 : 3;
        var weights = WeightsOf(indexBits);
        int subsets = one ? 1 : 2;
        for (int t = 0; t < 16; t++)
        {
            int index = bits.Read(IsAnchor(subsets, partition, t) ? indexBits - 1 : indexBits);
            int s = one ? 0 : SubsetOf(2, partition, t);
            for (int ch = 0; ch < 3; ch++)
            {
                int value = Blend(e[ch * 4 + s * 2], e[ch * 4 + s * 2 + 1], weights[index]);
                BinaryPrimitives.WriteUInt16LittleEndian(texels.Slice(t * 8 + ch * 2), Finish(value, signed));
            }
            BinaryPrimitives.WriteUInt16LittleEndian(texels.Slice(t * 8 + 6), 0x3C00);
        }
    }

    private static int SignExtend(int value, int bits)
    {
        int shift = 32 - bits;
        return (value << shift) >> shift;
    }

    private static int Unquantize(int value, int bits, bool signed)
    {
        if (!signed)
        {
            if (bits >= 15)
                return value;
            if (value == 0)
                return 0;
            if (value == (1 << bits) - 1)
                return 0xFFFF;
            return ((value << 16) + 0x8000) >> bits;
        }
        if (bits >= 16)
            return value;
        bool negative = value < 0;
        int magnitude = negative ? -value : value;
        int result = magnitude == 0 ? 0 : magnitude >= (1 << (bits - 1)) - 1 ? 0x7FFF : ((magnitude << 15) + 0x4000) >> (bits - 1);
        return negative ? -result : result;
    }

    private static ushort Finish(int value, bool signed)
    {
        if (!signed)
            return (ushort)((value * 31) >> 6);
        int scaled = value < 0 ? -((-value * 31) >> 5) : (value * 31) >> 5;
        return scaled < 0 ? (ushort)(0x8000 | -scaled) : (ushort)scaled;
    }

    // ---- partition and mode tables from the format specification ----

    private static readonly ushort[] Subsets2 =
    {
        0xcccc, 0x8888, 0xeeee, 0xecc8, 0xc880, 0xfeec, 0xfec8, 0xec80, 0xc800, 0xffec, 0xfe80, 0xe800, 0xffe8, 0xff00, 0xfff0, 0xf000,
        0xf710, 0x008e, 0x7100, 0x08ce, 0x008c, 0x7310, 0x3100, 0x8cce, 0x088c, 0x3110, 0x6666, 0x366c, 0x17e8, 0x0ff0, 0x718e, 0x399c,
        0xaaaa, 0xf0f0, 0x5a5a, 0x33cc, 0x3c3c, 0x55aa, 0x9696, 0xa55a, 0x73ce, 0x13c8, 0x324c, 0x3bdc, 0x6996, 0xc33c, 0x9966, 0x0660,
        0x0272, 0x04e4, 0x4e40, 0x2720, 0xc936, 0x936c, 0x39c6, 0x639c, 0x9336, 0x9cc6, 0x817e, 0xe718, 0xccf0, 0x0fcc, 0x7744, 0xee22,
    };

    private static readonly byte[] Anchor2 =
    {
        15, 15, 15, 15, 15, 15, 15, 15, 15, 15, 15, 15, 15, 15, 15, 15, 15, 2, 8, 2, 2, 8, 8, 15, 2, 8, 2, 2, 8, 8, 2, 2,
        15, 15, 6, 8, 2, 8, 15, 15, 2, 8, 2, 2, 2, 15, 15, 6, 6, 2, 6, 8, 15, 15, 2, 2, 15, 15, 15, 15, 15, 2, 2, 15,
    };

    private static readonly uint[] Subsets3 =
    {
        0xaa685050, 0x6a5a5040, 0x5a5a4200, 0x5450a0a8, 0xa5a50000, 0xa0a05050, 0x5555a0a0, 0x5a5a5050,
        0xaa550000, 0xaa555500, 0xaaaa5500, 0x90909090, 0x94949494, 0xa4a4a4a4, 0xa9a59450, 0x2a0a4250,
        0xa5945040, 0x0a425054, 0xa5a5a500, 0x55a0a0a0, 0xa8a85454, 0x6a6a4040, 0xa4a45000, 0x1a1a0500,
        0x0050a4a4, 0xaaa59090, 0x14696914, 0x69691400, 0xa08585a0, 0xaa821414, 0x50a4a450, 0x6a5a0200,
        0xa9a58000, 0x5090a0a8, 0xa8a09050, 0x24242424, 0x00aa5500, 0x24924924, 0x24499224, 0x50a50a50,
        0x500aa550, 0xaaaa4444, 0x66660000, 0xa5a0a5a0, 0x50a050a0, 0x69286928, 0x44aaaa44, 0x66666600,
        0xaa444444, 0x54a854a8, 0x95809580, 0x96969600, 0xa85454a8, 0x80959580, 0xaa141414, 0x96960000,
        0xaaaa1414, 0xa05050a0, 0xa0a5a5a0, 0x96000000, 0x40804080, 0xa9a8a9a8, 0xaaaaaa44, 0x2a4a5254,
    };

    private static readonly byte[] Anchor3First =
    {
        3, 3, 15, 15, 8, 3, 15, 15, 8, 8, 6, 6, 6, 5, 3, 3, 3, 3, 8, 15, 3, 3, 6, 10, 5, 8, 8, 6, 8, 5, 15, 15,
        8, 15, 3, 5, 6, 10, 8, 15, 15, 3, 15, 5, 15, 15, 15, 15, 3, 15, 5, 5, 5, 8, 5, 10, 5, 10, 8, 13, 15, 12, 3, 3,
    };

    private static readonly byte[] Anchor3Second =
    {
        15, 8, 8, 3, 15, 15, 3, 8, 15, 15, 15, 15, 15, 15, 15, 8, 15, 8, 15, 3, 15, 8, 15, 8, 3, 15, 6, 10, 15, 15, 10, 8,
        15, 3, 15, 10, 10, 8, 9, 10, 6, 15, 8, 15, 3, 6, 6, 8, 15, 3, 15, 15, 15, 15, 15, 15, 15, 15, 15, 15, 3, 15, 15, 8,
    };

    // mode bits, mode number, then per read: target (r, g, b w x y z, 12 partition), shift, bit count, reversed
    private static readonly (int Bits, int Mode, byte[] Reads)[] Bc6Modes =
    {
        (0b0, 0, new byte[] { 6, 4, 1, 0, 10, 4, 1, 0, 11, 4, 1, 0, 0, 0, 10, 0, 4, 0, 10, 0, 8, 0, 10, 0, 1, 0, 5, 0, 7, 4, 1, 0, 6, 0, 4, 0, 5, 0, 5, 0, 11, 0, 1, 0, 7, 0, 4, 0, 9, 0, 5, 0, 11, 1, 1, 0, 10, 0, 4, 0, 2, 0, 5, 0, 11, 2, 1, 0, 3, 0, 5, 0, 11, 3, 1, 0, 12, 0, 5, 0 }),
        (0b1, 1, new byte[] { 6, 5, 1, 0, 7, 4, 1, 0, 7, 5, 1, 0, 0, 0, 7, 0, 11, 0, 1, 0, 11, 1, 1, 0, 10, 4, 1, 0, 4, 0, 7, 0, 10, 5, 1, 0, 11, 2, 1, 0, 6, 4, 1, 0, 8, 0, 7, 0, 11, 3, 1, 0, 11, 5, 1, 0, 11, 4, 1, 0, 1, 0, 6, 0, 6, 0, 4, 0, 5, 0, 6, 0, 7, 0, 4, 0, 9, 0, 6, 0, 10, 0, 4, 0, 2, 0, 6, 0, 3, 0, 6, 0, 12, 0, 5, 0 }),
        (0b10, 2, new byte[] { 0, 0, 10, 0, 4, 0, 10, 0, 8, 0, 10, 0, 1, 0, 5, 0, 0, 10, 1, 0, 6, 0, 4, 0, 5, 0, 4, 0, 4, 10, 1, 0, 11, 0, 1, 0, 7, 0, 4, 0, 9, 0, 4, 0, 8, 10, 1, 0, 11, 1, 1, 0, 10, 0, 4, 0, 2, 0, 5, 0, 11, 2, 1, 0, 3, 0, 5, 0, 11, 3, 1, 0, 12, 0, 5, 0 }),
        (0b110, 3, new byte[] { 0, 0, 10, 0, 4, 0, 10, 0, 8, 0, 10, 0, 1, 0, 4, 0, 0, 10, 1, 0, 7, 4, 1, 0, 6, 0, 4, 0, 5, 0, 5, 0, 4, 10, 1, 0, 7, 0, 4, 0, 9, 0, 4, 0, 8, 10, 1, 0, 11, 1, 1, 0, 10, 0, 4, 0, 2, 0, 4, 0, 11, 0, 1, 0, 11, 2, 1, 0, 3, 0, 4, 0, 6, 4, 1, 0, 11, 3, 1, 0, 12, 0, 5, 0 }),
        (0b1010, 4, new byte[] { 0, 0, 10, 0, 4, 0, 10, 0, 8, 0, 10, 0, 1, 0, 4, 0, 0, 10, 1, 0, 10, 4, 1, 0, 6, 0, 4, 0, 5, 0, 4, 0, 4, 10, 1, 0, 11, 0, 1, 0, 7, 0, 4, 0, 9, 0, 5, 0, 8, 10, 1, 0, 10, 0, 4, 0, 2, 0, 4, 0, 11, 1, 1, 0, 11, 2, 1, 0, 3, 0, 4, 0, 11, 4, 1, 0, 11, 3, 1, 0, 12, 0, 5, 0 }),
        (0b1110, 5, new byte[] { 0, 0, 9, 0, 10, 4, 1, 0, 4, 0, 9, 0, 6, 4, 1, 0, 8, 0, 9, 0, 11, 4, 1, 0, 1, 0, 5, 0, 7, 4, 1, 0, 6, 0, 4, 0, 5, 0, 5, 0, 11, 0, 1, 0, 7, 0, 4, 0, 9, 0, 5, 0, 11, 1, 1, 0, 10, 0, 4, 0, 2, 0, 5, 0, 11, 2, 1, 0, 3, 0, 5, 0, 11, 3, 1, 0, 12, 0, 5, 0 }),
        (0b10010, 6, new byte[] { 0, 0, 8, 0, 7, 4, 1, 0, 10, 4, 1, 0, 4, 0, 8, 0, 11, 2, 1, 0, 6, 4, 1, 0, 8, 0, 8, 0, 11, 3, 1, 0, 11, 4, 1, 0, 1, 0, 6, 0, 6, 0, 4, 0, 5, 0, 5, 0, 11, 0, 1, 0, 7, 0, 4, 0, 9, 0, 5, 0, 11, 1, 1, 0, 10, 0, 4, 0, 2, 0, 6, 0, 3, 0, 6, 0, 12, 0, 5, 0 }),
        (0b10110, 7, new byte[] { 0, 0, 8, 0, 11, 0, 1, 0, 10, 4, 1, 0, 4, 0, 8, 0, 6, 5, 1, 0, 6, 4, 1, 0, 8, 0, 8, 0, 7, 5, 1, 0, 11, 4, 1, 0, 1, 0, 5, 0, 7, 4, 1, 0, 6, 0, 4, 0, 5, 0, 6, 0, 7, 0, 4, 0, 9, 0, 5, 0, 11, 1, 1, 0, 10, 0, 4, 0, 2, 0, 5, 0, 11, 2, 1, 0, 3, 0, 5, 0, 11, 3, 1, 0, 12, 0, 5, 0 }),
        (0b11010, 8, new byte[] { 0, 0, 8, 0, 11, 1, 1, 0, 10, 4, 1, 0, 4, 0, 8, 0, 10, 5, 1, 0, 6, 4, 1, 0, 8, 0, 8, 0, 11, 5, 1, 0, 11, 4, 1, 0, 1, 0, 5, 0, 7, 4, 1, 0, 6, 0, 4, 0, 5, 0, 5, 0, 11, 0, 1, 0, 7, 0, 4, 0, 9, 0, 6, 0, 10, 0, 4, 0, 2, 0, 5, 0, 11, 2, 1, 0, 3, 0, 5, 0, 11, 3, 1, 0, 12, 0, 5, 0 }),
        (0b11110, 9, new byte[] { 0, 0, 6, 0, 7, 4, 1, 0, 11, 0, 1, 0, 11, 1, 1, 0, 10, 4, 1, 0, 4, 0, 6, 0, 6, 5, 1, 0, 10, 5, 1, 0, 11, 2, 1, 0, 6, 4, 1, 0, 8, 0, 6, 0, 7, 5, 1, 0, 11, 3, 1, 0, 11, 5, 1, 0, 11, 4, 1, 0, 1, 0, 6, 0, 6, 0, 4, 0, 5, 0, 6, 0, 7, 0, 4, 0, 9, 0, 6, 0, 10, 0, 4, 0, 2, 0, 6, 0, 3, 0, 6, 0, 12, 0, 5, 0 }),
        (0b11, 10, new byte[] { 0, 0, 10, 0, 4, 0, 10, 0, 8, 0, 10, 0, 1, 0, 10, 0, 5, 0, 10, 0, 9, 0, 10, 0 }),
        (0b111, 11, new byte[] { 0, 0, 10, 0, 4, 0, 10, 0, 8, 0, 10, 0, 1, 0, 9, 0, 0, 10, 1, 0, 5, 0, 9, 0, 4, 10, 1, 0, 9, 0, 9, 0, 8, 10, 1, 0 }),
        (0b1011, 12, new byte[] { 0, 0, 10, 0, 4, 0, 10, 0, 8, 0, 10, 0, 1, 0, 8, 0, 0, 10, 2, 1, 5, 0, 8, 0, 4, 10, 2, 1, 9, 0, 8, 0, 8, 10, 2, 1 }),
        (0b1111, 13, new byte[] { 0, 0, 10, 0, 4, 0, 10, 0, 8, 0, 10, 0, 1, 0, 4, 0, 0, 10, 6, 1, 5, 0, 4, 0, 4, 10, 6, 1, 9, 0, 4, 0, 8, 10, 6, 1 }),
    };

    // base width then delta widths for red green blue, per mode number
    private static readonly byte[][] Bc6Bits =
    {
        new byte[] { 10, 7, 11, 11, 11, 9, 8, 8, 8, 6, 10, 11, 12, 16 },
        new byte[] { 5, 6, 5, 4, 4, 5, 6, 5, 5, 6, 10, 9, 8, 4 },
        new byte[] { 5, 6, 4, 5, 4, 5, 5, 6, 5, 6, 10, 9, 8, 4 },
        new byte[] { 5, 6, 4, 4, 5, 5, 5, 5, 6, 6, 10, 9, 8, 4 },
    };
}
