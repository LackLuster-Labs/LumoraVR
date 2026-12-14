// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Threading.Tasks;

namespace Lumora.Godot.Hooks;

// bc6h blocks to half floats for graphics chips that cant sample them. most phone chips cant and the stock android
// build has no decoder for godot to fall back on, so without this a bake just never shows there - xlinka
internal static class Bc6hDecoder
{
    // twelve fields, red green blue of the four endpoints, region one takes 0 and 1 and region two 2 and 3 - xlinka
    private sealed class Mode(int regions, bool transformed, int bits, int deltaR, int deltaG, int deltaB, string layout)
    {
        public readonly int Regions = regions;
        public readonly bool Transformed = transformed;
        public readonly int Bits = bits;
        public readonly int[] Delta = { deltaR, deltaG, deltaB };
        public readonly (int Field, int Bit)[] Layout = Parse(layout);

        // each field's bits in block order, a range runs from its right hand bit to its left one - xlinka
        private static (int, int)[] Parse(string layout)
        {
            var bits = new List<(int, int)>();
            foreach (var token in layout.Split(' ', StringSplitOptions.RemoveEmptyEntries))
            {
                int channel = "rgb".IndexOf(token[0]), endpoint = token[1] - '0';
                int field = endpoint * 3 + channel;
                var range = token[3..^1].Split(':');
                int from = int.Parse(range[^1]), to = int.Parse(range[0]);
                for (int bit = from; ; bit += to >= from ? 1 : -1)
                {
                    bits.Add((field, bit));
                    if (bit == to) break;
                }
            }
            return bits.ToArray();
        }
    }

    private static readonly Mode?[] Modes = Build();

    private static Mode?[] Build()
    {
        var modes = new Mode?[32];
        modes[0] = new(2, true, 10, 5, 5, 5, "g2[4] b2[4] b3[4] r0[9:0] g0[9:0] b0[9:0] r1[4:0] g3[4] g2[3:0] g1[4:0] b3[0] g3[3:0] b1[4:0] b3[1] b2[3:0] r2[4:0] b3[2] r3[4:0] b3[3]");
        modes[1] = new(2, true, 7, 6, 6, 6, "g2[5] g3[4] g3[5] r0[6:0] b3[0] b3[1] b2[4] g0[6:0] b2[5] b3[2] g2[4] b0[6:0] b3[3] b3[5] b3[4] r1[5:0] g2[3:0] g1[5:0] g3[3:0] b1[5:0] b2[3:0] r2[5:0] r3[5:0]");
        modes[2] = new(2, true, 11, 5, 4, 4, "r0[9:0] g0[9:0] b0[9:0] r1[4:0] r0[10] g2[3:0] g1[3:0] g0[10] b3[0] g3[3:0] b1[3:0] b0[10] b3[1] b2[3:0] r2[4:0] b3[2] r3[4:0] b3[3]");
        modes[6] = new(2, true, 11, 4, 5, 4, "r0[9:0] g0[9:0] b0[9:0] r1[3:0] r0[10] g3[4] g2[3:0] g1[4:0] g0[10] g3[3:0] b1[3:0] b0[10] b3[1] b2[3:0] r2[3:0] b3[0] b3[2] r3[3:0] g2[4] b3[3]");
        modes[10] = new(2, true, 11, 4, 4, 5, "r0[9:0] g0[9:0] b0[9:0] r1[3:0] r0[10] b2[4] g2[3:0] g1[3:0] g0[10] b3[0] g3[3:0] b1[4:0] b0[10] b2[3:0] r2[3:0] b3[1] b3[2] r3[3:0] b3[4] b3[3]");
        modes[14] = new(2, true, 9, 5, 5, 5, "r0[8:0] b2[4] g0[8:0] g2[4] b0[8:0] b3[4] r1[4:0] g3[4] g2[3:0] g1[4:0] b3[0] g3[3:0] b1[4:0] b3[1] b2[3:0] r2[4:0] b3[2] r3[4:0] b3[3]");
        modes[18] = new(2, true, 8, 6, 5, 5, "r0[7:0] g3[4] b2[4] g0[7:0] b3[2] g2[4] b0[7:0] b3[3] b3[4] r1[5:0] g2[3:0] g1[4:0] b3[0] g3[3:0] b1[4:0] b3[1] b2[3:0] r2[5:0] r3[5:0]");
        modes[22] = new(2, true, 8, 5, 6, 5, "r0[7:0] b3[0] b2[4] g0[7:0] g2[5] g2[4] b0[7:0] g3[5] b3[4] r1[4:0] g3[4] g2[3:0] g1[5:0] g3[3:0] b1[4:0] b3[1] b2[3:0] r2[4:0] b3[2] r3[4:0] b3[3]");
        modes[26] = new(2, true, 8, 5, 5, 6, "r0[7:0] b3[1] b2[4] g0[7:0] b2[5] g2[4] b0[7:0] b3[5] b3[4] r1[4:0] g3[4] g2[3:0] g1[4:0] b3[0] g3[3:0] b1[5:0] b2[3:0] r2[4:0] b3[2] r3[4:0] b3[3]");
        modes[30] = new(2, false, 6, 6, 6, 6, "r0[5:0] g3[4] b3[0] b3[1] b2[4] g0[5:0] g2[5] b2[5] b3[2] g2[4] b0[5:0] g3[5] b3[3] b3[5] b3[4] r1[5:0] g2[3:0] g1[5:0] g3[3:0] b1[5:0] b2[3:0] r2[5:0] r3[5:0]");
        modes[3] = new(1, false, 10, 10, 10, 10, "r0[9:0] g0[9:0] b0[9:0] r1[9:0] g1[9:0] b1[9:0]");
        modes[7] = new(1, true, 11, 9, 9, 9, "r0[9:0] g0[9:0] b0[9:0] r1[8:0] r0[10] g1[8:0] g0[10] b1[8:0] b0[10]");
        modes[11] = new(1, true, 12, 8, 8, 8, "r0[9:0] g0[9:0] b0[9:0] r1[7:0] r0[10:11] g1[7:0] g0[10:11] b1[7:0] b0[10:11]");
        modes[15] = new(1, true, 16, 4, 4, 4, "r0[9:0] g0[9:0] b0[9:0] r1[3:0] r0[10:15] g1[3:0] g0[10:15] b1[3:0] b0[10:15]");
        return modes;
    }

    // which texels take the second region, bit n for texel n, and where that region's anchor index sits - xlinka
    private static readonly ushort[] Partitions =
    {
        0xCCCC, 0x8888, 0xEEEE, 0xECC8, 0xC880, 0xFEEC, 0xFEC8, 0xEC80, 0xC800, 0xFFEC, 0xFE80, 0xE800, 0xFFE8, 0xFF00, 0xFFF0, 0xF000,
        0xF710, 0x008E, 0x7100, 0x08CE, 0x008C, 0x7310, 0x3100, 0x8CCE, 0x088C, 0x3110, 0x6666, 0x366C, 0x17E8, 0x0FF0, 0x718E, 0x399C,
    };

    private static readonly byte[] Anchors =
    {
        15, 15, 15, 15, 15, 15, 15, 15, 15, 15, 15, 15, 15, 15, 15, 15,
        15, 2, 8, 2, 2, 8, 8, 15, 2, 8, 2, 2, 8, 8, 2, 2,
    };

    private static readonly int[] Weights3 = { 0, 9, 18, 27, 37, 46, 55, 64 };
    private static readonly int[] Weights4 = { 0, 4, 9, 13, 17, 21, 26, 30, 34, 38, 43, 47, 51, 55, 60, 64 };

    // rows of blocks in parallel, texels past the image edge dropped. shared puts each texel in 4 bytes, nine bit
    // mantissas under one exponent, which every vulkan chip samples and which halves the half float size. it holds no
    // negatives so signed blocks always come out as half floats with alpha one - xlinka
    public static void Decode(byte[] blocks, int width, int height, bool signed, bool shared, byte[] texels)
    {
        int across = (width + 3) / 4, down = (height + 3) / 4;
        shared &= !signed;
        int size = shared ? 4 : 8;
        if (blocks.Length < (long)across * down * 16 || texels.Length < (long)width * height * size)
            throw new ArgumentException("Block or texel buffer too small");
        Parallel.For(0, down, by =>
        {
            Span<ushort> rgb = stackalloc ushort[48];
            for (int bx = 0; bx < across; bx++)
            {
                Block(blocks.AsSpan((by * across + bx) * 16, 16), signed, rgb);
                for (int y = 0; y < 4 && by * 4 + y < height; y++)
                    for (int x = 0; x < 4 && bx * 4 + x < width; x++)
                    {
                        var to = texels.AsSpan((int)(((long)(by * 4 + y) * width + bx * 4 + x) * size), size);
                        int p = (y * 4 + x) * 3;
                        if (shared)
                        {
                            BinaryPrimitives.WriteUInt32LittleEndian(to, SharedExponent(
                                (float)BitConverter.UInt16BitsToHalf(rgb[p]), (float)BitConverter.UInt16BitsToHalf(rgb[p + 1]),
                                (float)BitConverter.UInt16BitsToHalf(rgb[p + 2])));
                            continue;
                        }
                        BinaryPrimitives.WriteUInt16LittleEndian(to, rgb[p]);
                        BinaryPrimitives.WriteUInt16LittleEndian(to[2..], rgb[p + 1]);
                        BinaryPrimitives.WriteUInt16LittleEndian(to[4..], rgb[p + 2]);
                        BinaryPrimitives.WriteUInt16LittleEndian(to[6..], 0x3C00);
                    }
            }
        });
    }

    // the shared exponent packing as the format defines it, rounded to nearest, red in the low bits - xlinka
    public static uint SharedExponent(float r, float g, float b)
    {
        const float largest = 65408f;
        r = float.IsNaN(r) ? 0f : System.Math.Clamp(r, 0f, largest);
        g = float.IsNaN(g) ? 0f : System.Math.Clamp(g, 0f, largest);
        b = float.IsNaN(b) ? 0f : System.Math.Clamp(b, 0f, largest);
        float top = System.Math.Max(r, System.Math.Max(g, b));
        int exponent = System.Math.Max(-16, top > 0f ? (int)System.Math.Floor(System.Math.Log2(top)) : -16) + 16;
        if (System.Math.Floor(top / System.Math.ScaleB(1.0, exponent - 24) + 0.5) >= 512) exponent++;
        double step = System.Math.ScaleB(1.0, exponent - 24);
        uint Part(float v) => (uint)System.Math.Min(511.0, System.Math.Floor(v / step + 0.5));
        return Part(r) | Part(g) << 9 | Part(b) << 18 | (uint)exponent << 27;
    }

    private struct Bits(ulong low, ulong high)
    {
        private int _at;

        public int Read(int count)
        {
            int value = 0;
            for (int i = 0; i < count; i++, _at++)
                value |= (int)((_at < 64 ? low >> _at : high >> (_at - 64)) & 1) << i;
            return value;
        }
    }

    // reserved modes decode to black like the format says - xlinka
    private static void Block(ReadOnlySpan<byte> block, bool signed, Span<ushort> rgb)
    {
        var bits = new Bits(BinaryPrimitives.ReadUInt64LittleEndian(block), BinaryPrimitives.ReadUInt64LittleEndian(block[8..]));
        int index = bits.Read(2);
        if (index > 1) index |= bits.Read(3) << 2;
        if (Modes[index] is not { } mode)
        {
            rgb[..48].Clear();
            return;
        }
        Span<int> e = stackalloc int[12];
        e.Clear();
        foreach (var (field, bit) in mode.Layout)
            e[field] |= bits.Read(1) << bit;
        int partition = mode.Regions == 2 ? bits.Read(5) : 0;
        int ends = mode.Regions * 2, mask = (1 << mode.Bits) - 1;
        if (mode.Transformed)
            for (int i = 1; i < ends; i++)
                for (int c = 0; c < 3; c++)
                    e[i * 3 + c] = (e[c] + Extend(e[i * 3 + c], mode.Delta[c])) & mask;
        for (int i = 0; i < ends * 3; i++)
            e[i] = Unquantize(signed ? Extend(e[i], mode.Bits) : e[i], mode.Bits, signed);
        int anchor = mode.Regions == 2 ? Anchors[partition] : 0;
        int second = mode.Regions == 2 ? Partitions[partition] : 0;
        int width = mode.Regions == 2 ? 3 : 4;
        var weights = mode.Regions == 2 ? Weights3 : Weights4;
        for (int p = 0; p < 16; p++)
        {
            int weight = weights[bits.Read(p == 0 || (mode.Regions == 2 && p == anchor) ? width - 1 : width)];
            int region = (second >> p) & 1;
            for (int c = 0; c < 3; c++)
            {
                int a = e[region * 6 + c], b = e[region * 6 + 3 + c];
                rgb[p * 3 + c] = Finish(((64 - weight) * a + weight * b + 32) >> 6, signed);
            }
        }
    }

    private static int Extend(int value, int bits) => bits >= 32 ? value : (value << (32 - bits)) >> (32 - bits);

    private static int Unquantize(int value, int bits, bool signed)
    {
        if (!signed)
        {
            if (bits >= 15 || value == 0) return value;
            if (value == (1 << bits) - 1) return 0xFFFF;
            return ((value << 16) + 0x8000) >> bits;
        }
        if (bits >= 16) return value;
        bool negative = value < 0;
        if (negative) value = -value;
        int result = value == 0 ? 0 : value >= (1 << (bits - 1)) - 1 ? 0x7FFF : ((value << 15) + 0x4000) >> (bits - 1);
        return negative ? -result : result;
    }

    private static ushort Finish(int value, bool signed)
    {
        if (!signed) return (ushort)((value * 31) >> 6);
        return value < 0 ? (ushort)(0x8000 | ((-value * 31) >> 5)) : (ushort)((value * 31) >> 5);
    }
}
