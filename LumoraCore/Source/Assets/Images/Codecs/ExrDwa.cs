// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace Lumora.Core.Assets;

// DWAA and DWAB are the same block with 32 or 256 rows, colour goes through an 8x8 DCT in a perceptual curve
// RGB triples as luma and chroma, alpha runs, anything else deflated - xlinka
internal static class ExrDwa
{
    private const int Unknown = 0;
    private const int LossyDct = 1;
    private const int Rle = 2;

    private readonly record struct Rule(string Suffix, int Scheme, int Type, int CscIndex, bool CaseInsensitive)
    {
        public bool Matches(string suffix, int type) => Type == type
            && (CaseInsensitive ? string.Equals(Suffix, suffix, StringComparison.OrdinalIgnoreCase) : Suffix == suffix);
    }

    // files before the rules were written into each block use these
    private static readonly Rule[] OldRules =
    {
        new("r", LossyDct, ExrChannel.Half, 0, true),
        new("red", LossyDct, ExrChannel.Half, 0, true),
        new("g", LossyDct, ExrChannel.Half, 1, true),
        new("grn", LossyDct, ExrChannel.Half, 1, true),
        new("green", LossyDct, ExrChannel.Half, 1, true),
        new("b", LossyDct, ExrChannel.Half, 2, true),
        new("blu", LossyDct, ExrChannel.Half, 2, true),
        new("blue", LossyDct, ExrChannel.Half, 2, true),
        new("y", LossyDct, ExrChannel.Half, -1, true),
        new("by", LossyDct, ExrChannel.Half, -1, true),
        new("ry", LossyDct, ExrChannel.Half, -1, true),
        new("a", Rle, ExrChannel.UInt, -1, true),
        new("a", Rle, ExrChannel.Half, -1, true),
        new("a", Rle, ExrChannel.Float, -1, true),
    };

    private static readonly int[] ZigZag =
    {
        0, 1, 5, 6, 14, 15, 27, 28,
        2, 4, 7, 13, 16, 26, 29, 42,
        3, 8, 12, 17, 25, 30, 41, 43,
        9, 11, 18, 24, 31, 40, 44, 53,
        10, 19, 23, 32, 39, 45, 52, 54,
        20, 22, 33, 38, 46, 51, 55, 60,
        21, 34, 37, 47, 50, 56, 59, 61,
        35, 36, 48, 49, 57, 58, 62, 63,
    };

    private sealed class Plane
    {
        public int Scheme;
        public int Width;
        public int Height;
        public int Bytes;
        public int Offset;
        public readonly List<int> Rows = new();
    }

    public static byte[] Decode(byte[] packed, int offset, int length, int rawSize, ExrBox range, IReadOnlyList<ExrChannel> channels)
    {
        var raw = new byte[rawSize];
        if (length == 0)
            return raw;
        if (length < 88)
            throw new InvalidDataException("DWA block is shorter than its header");

        var counters = new long[11];
        for (int i = 0; i < 11; i++)
            counters[i] = BinaryPrimitives.ReadInt64LittleEndian(packed.AsSpan(offset + i * 8));
        long version = counters[0];
        long unknownRaw = counters[1], unknownPacked = counters[2], acPacked = counters[3], dcPacked = counters[4];
        long rlePacked = counters[5], rleUnpacked = counters[6], rleRaw = counters[7];
        long acCount = counters[8], dcCount = counters[9], acKind = counters[10];
        foreach (long c in counters)
            if (c < 0 || c > int.MaxValue)
                throw new InvalidDataException("DWA header counts are out of range");

        int at = offset + 88;
        int end = offset + length;
        Rule[] rules;
        if (version >= 2)
        {
            if (at + 2 > end)
                throw new InvalidDataException("DWA rules are cut short");
            int ruleBytes = BinaryPrimitives.ReadUInt16LittleEndian(packed.AsSpan(at));
            if (ruleBytes < 2 || at + ruleBytes > end)
                throw new InvalidDataException("DWA rules are out of range");
            int rulesEnd = at + ruleBytes;
            at += 2;
            var read = new List<Rule>();
            while (at < rulesEnd)
            {
                int zero = Array.IndexOf(packed, (byte)0, at, rulesEnd - at);
                if (zero < 0 || zero + 2 >= rulesEnd)
                    throw new InvalidDataException("DWA rule is cut short");
                string suffix = Encoding.UTF8.GetString(packed, at, zero - at);
                int value = packed[zero + 1];
                int type = packed[zero + 2];
                int csc = (value >> 4) - 1;
                int scheme = (value >> 2) & 3;
                if (csc < -1 || csc >= 3 || scheme > Rle)
                    throw new InvalidDataException("DWA rule is out of range");
                read.Add(new Rule(suffix, scheme, type, csc, (value & 1) != 0));
                at = zero + 3;
            }
            rules = read.ToArray();
        }
        else
        {
            rules = OldRules;
        }

        // classify, the last rule a channel matches decides it, RGB triples under one prefix go together
        int count = channels.Count;
        var planes = new Plane[count];
        var triples = new SortedDictionary<string, int[]>(StringComparer.Ordinal);
        for (int c = 0; c < count; c++)
        {
            var channel = channels[c];
            string name = channel.Name;
            int dot = name.LastIndexOf('.');
            string prefix = dot >= 0 ? name.Substring(0, dot) : "";
            string suffix = dot >= 0 ? name.Substring(dot + 1) : name;
            if (!triples.TryGetValue(prefix, out var triple))
                triples[prefix] = triple = new[] { -1, -1, -1 };
            var plane = planes[c] = new Plane
            {
                Width = ExrBox.Samples(channel.XSampling, range.MinX, range.MaxX),
                Height = ExrBox.Samples(channel.YSampling, range.MinY, range.MaxY),
                Bytes = channel.Bytes,
            };
            foreach (var rule in rules)
            {
                if (!rule.Matches(suffix, channel.Type))
                    continue;
                plane.Scheme = rule.Scheme;
                if (rule.CscIndex >= 0)
                    triple[rule.CscIndex] = c;
            }
        }

        var sets = new List<int[]>();
        foreach (var triple in triples.Values)
        {
            if (triple[0] < 0 || triple[1] < 0 || triple[2] < 0)
                continue;
            var r = channels[triple[0]];
            var g = channels[triple[1]];
            var b = channels[triple[2]];
            if (r.XSampling != g.XSampling || r.XSampling != b.XSampling || g.YSampling != r.YSampling || g.YSampling != b.YSampling)
                continue;
            sets.Add(triple);
        }

        var schemeOffset = new int[3];
        foreach (var plane in planes)
        {
            if (plane.Scheme == LossyDct)
                continue;
            plane.Offset = schemeOffset[plane.Scheme];
            schemeOffset[plane.Scheme] += plane.Width * plane.Height * plane.Bytes;
        }

        int o = 0;
        for (int y = range.MinY; y <= range.MaxY; y++)
        {
            for (int c = 0; c < count; c++)
            {
                if (ExrBox.Mod(y, channels[c].YSampling) != 0)
                    continue;
                planes[c].Rows.Add(o);
                o += planes[c].Width * planes[c].Bytes;
            }
        }
        if (o != rawSize)
            throw new InvalidDataException("DWA block size does not match its channels");

        if (unknownPacked + acPacked + dcPacked + rlePacked > end - at)
            throw new InvalidDataException("DWA sections run past the block");
        int unknownAt = at;
        int acAt = unknownAt + (int)unknownPacked;
        int dcAt = acAt + (int)acPacked;
        int rleAt = dcAt + (int)dcPacked;

        byte[] unknown = unknownPacked > 0 ? ExrDecoder.Inflate(packed, unknownAt, (int)unknownPacked, (int)unknownRaw) : Array.Empty<byte>();
        if (unknown.Length < schemeOffset[Unknown])
            throw new InvalidDataException("DWA plain section is short");

        var ac = new ushort[acCount];
        if (acPacked > 0)
        {
            if (acKind == 0)
            {
                ExrHuffman.Decode(packed.AsSpan(acAt, (int)acPacked), ac);
            }
            else if (acKind == 1)
            {
                var bytes = ExrDecoder.Inflate(packed, acAt, (int)acPacked, (int)(acCount * 2));
                for (int i = 0; i < ac.Length; i++)
                    ac[i] = BinaryPrimitives.ReadUInt16LittleEndian(bytes.AsSpan(i * 2));
            }
            else
            {
                throw new InvalidDataException("DWA coefficients use an unknown packing");
            }
        }

        var dc = new ushort[dcCount];
        if (dcPacked > 0)
        {
            var bytes = ExrDecoder.Inflate(packed, dcAt, (int)dcPacked, (int)(dcCount * 2));
            ExrDecoder.Unpredict(bytes);
            bytes = ExrDecoder.Uninterleave(bytes);
            for (int i = 0; i < dc.Length; i++)
                dc[i] = BinaryPrimitives.ReadUInt16LittleEndian(bytes.AsSpan(i * 2));
        }

        var rle = Array.Empty<byte>();
        if (rleRaw > 0)
        {
            var runs = ExrDecoder.Inflate(packed, rleAt, (int)rlePacked, (int)rleUnpacked);
            rle = new byte[rleRaw];
            if (ExrDecoder.Unrun(runs, rle) != rleRaw)
                throw new InvalidDataException("DWA alpha runs do not fill their section");
        }
        if (rle.Length < schemeOffset[Rle])
            throw new InvalidDataException("DWA alpha section is short");

        var done = new bool[count];
        int acAtValue = 0, dcAtValue = 0;
        var toLinear = ToLinear;
        foreach (var set in sets)
        {
            foreach (int c in set)
                if (planes[c].Scheme != LossyDct)
                    throw new InvalidDataException("DWA colour triple is not all DCT");
            var plane = planes[set[0]];
            var types = new[] { channels[set[0]].Type, channels[set[1]].Type, channels[set[2]].Type };
            Dct(raw, new[] { planes[set[0]], planes[set[1]], planes[set[2]] }, types, plane.Width, plane.Height, toLinear, ac, ref acAtValue, dc, ref dcAtValue);
            foreach (int c in set)
                done[c] = true;
        }

        for (int c = 0; c < count; c++)
        {
            if (done[c])
                continue;
            var plane = planes[c];
            switch (plane.Scheme)
            {
                case LossyDct:
                    Dct(raw, new[] { plane }, new[] { channels[c].Type }, plane.Width, plane.Height, channels[c].Linear ? null : toLinear,
                        ac, ref acAtValue, dc, ref dcAtValue);
                    break;
                case Rle:
                    {
                        int area = plane.Width * plane.Height;
                        for (int row = 0; row < plane.Rows.Count; row++)
                        {
                            int dst = plane.Rows[row];
                            for (int x = 0; x < plane.Width; x++)
                                for (int b = 0; b < plane.Bytes; b++)
                                    raw[dst + x * plane.Bytes + b] = rle[plane.Offset + b * area + row * plane.Width + x];
                        }
                        break;
                    }
                default:
                    {
                        int line = plane.Width * plane.Bytes;
                        for (int row = 0; row < plane.Rows.Count; row++)
                            Buffer.BlockCopy(unknown, plane.Offset + row * line, raw, plane.Rows[row], line);
                        break;
                    }
            }
        }
        return raw;
    }

    // ushort run marks, ff00 ends the block, ffnn skips nn zeros, anything else is the next coefficient
    private static int Unrun(ushort[] ac, ref int at, Span<ushort> zig)
    {
        int last = 0;
        int k = 1;
        while (k < 64)
        {
            if (at >= ac.Length)
                throw new InvalidDataException("DWA coefficients run out");
            ushort v = ac[at++];
            if (v == 0xff00)
                k = 64;
            else if (v >> 8 == 0xff)
                k += v & 0xff;
            else
            {
                last = k;
                zig[k++] = v;
            }
        }
        return last;
    }

    private static readonly float IdctA = .5f * MathF.Cos(3.14159f / 4.0f);
    private static readonly float IdctB = .5f * MathF.Cos(3.14159f / 16.0f);
    private static readonly float IdctC = .5f * MathF.Cos(3.14159f / 8.0f);
    private static readonly float IdctD = .5f * MathF.Cos(3.0f * 3.14159f / 16.0f);
    private static readonly float IdctE = .5f * MathF.Cos(5.0f * 3.14159f / 16.0f);
    private static readonly float IdctF = .5f * MathF.Cos(3.0f * 3.14159f / 8.0f);
    private static readonly float IdctG = .5f * MathF.Cos(7.0f * 3.14159f / 16.0f);

    // rows then columns in the same operation order the OpenEXR library uses so halves land on the same bits
    private static void Idct(Span<float> d)
    {
        float a = IdctA, b = IdctB, c = IdctC, dd = IdctD, e = IdctE, f = IdctF, g = IdctG;
        Span<float> alpha = stackalloc float[4];
        Span<float> beta = stackalloc float[4];
        Span<float> theta = stackalloc float[4];
        Span<float> gamma = stackalloc float[4];
        for (int row = 0; row < 8; row++)
        {
            var r = d.Slice(row * 8, 8);
            alpha[0] = c * r[2];
            alpha[1] = f * r[2];
            alpha[2] = c * r[6];
            alpha[3] = f * r[6];
            beta[0] = b * r[1] + dd * r[3] + e * r[5] + g * r[7];
            beta[1] = dd * r[1] - g * r[3] - b * r[5] - e * r[7];
            beta[2] = e * r[1] - b * r[3] + g * r[5] + dd * r[7];
            beta[3] = g * r[1] - e * r[3] + dd * r[5] - b * r[7];
            theta[0] = a * (r[0] + r[4]);
            theta[3] = a * (r[0] - r[4]);
            theta[1] = alpha[0] + alpha[3];
            theta[2] = alpha[1] - alpha[2];
            gamma[0] = theta[0] + theta[1];
            gamma[1] = theta[3] + theta[2];
            gamma[2] = theta[3] - theta[2];
            gamma[3] = theta[0] - theta[1];
            r[0] = gamma[0] + beta[0];
            r[1] = gamma[1] + beta[1];
            r[2] = gamma[2] + beta[2];
            r[3] = gamma[3] + beta[3];
            r[4] = gamma[3] - beta[3];
            r[5] = gamma[2] - beta[2];
            r[6] = gamma[1] - beta[1];
            r[7] = gamma[0] - beta[0];
        }
        for (int col = 0; col < 8; col++)
        {
            alpha[0] = c * d[16 + col];
            alpha[1] = f * d[16 + col];
            alpha[2] = c * d[48 + col];
            alpha[3] = f * d[48 + col];
            beta[0] = b * d[8 + col] + dd * d[24 + col] + e * d[40 + col] + g * d[56 + col];
            beta[1] = dd * d[8 + col] - g * d[24 + col] - b * d[40 + col] - e * d[56 + col];
            beta[2] = e * d[8 + col] - b * d[24 + col] + g * d[40 + col] + dd * d[56 + col];
            beta[3] = g * d[8 + col] - e * d[24 + col] + dd * d[40 + col] - b * d[56 + col];
            theta[0] = a * (d[col] + d[32 + col]);
            theta[3] = a * (d[col] - d[32 + col]);
            theta[1] = alpha[0] + alpha[3];
            theta[2] = alpha[1] - alpha[2];
            gamma[0] = theta[0] + theta[1];
            gamma[1] = theta[3] + theta[2];
            gamma[2] = theta[3] - theta[2];
            gamma[3] = theta[0] - theta[1];
            d[col] = gamma[0] + beta[0];
            d[8 + col] = gamma[1] + beta[1];
            d[16 + col] = gamma[2] + beta[2];
            d[24 + col] = gamma[3] + beta[3];
            d[32 + col] = gamma[3] - beta[3];
            d[40 + col] = gamma[2] - beta[2];
            d[48 + col] = gamma[1] - beta[1];
            d[56 + col] = gamma[0] - beta[0];
        }
    }

    private static void Dct(byte[] raw, Plane[] planes, int[] types, int width, int height, ushort[]? toLinear,
        ushort[] ac, ref int acAt, ushort[] dc, ref int dcAt)
    {
        int comps = planes.Length;
        int blocksX = (width + 7) / 8;
        int blocksY = (height + 7) / 8;
        int blocks = blocksX * blocksY;
        if ((long)dcAt + (long)comps * blocks > dc.Length)
            throw new InvalidDataException("DWA block runs out of DC values");

        var data = new float[comps][];
        var rowBlock = new ushort[comps][];
        for (int c = 0; c < comps; c++)
        {
            data[c] = new float[64];
            rowBlock[c] = new ushort[blocksX * 64];
        }
        Span<ushort> zig = stackalloc ushort[64];
        int dcBase = dcAt;
        int block = 0;

        for (int by = 0; by < blocksY; by++)
        {
            for (int bx = 0; bx < blocksX; bx++, block++)
            {
                for (int c = 0; c < comps; c++)
                {
                    zig.Clear();
                    zig[0] = dc[dcBase + c * blocks + block];
                    int last = Unrun(ac, ref acAt, zig);
                    var d = data[c];
                    if (last == 0)
                    {
                        float v = (float)BitConverter.UInt16BitsToHalf(zig[0]) * 3.535536e-01f * 3.535536e-01f;
                        Array.Fill(d, v);
                    }
                    else
                    {
                        for (int i = 0; i < 64; i++)
                            d[i] = (float)BitConverter.UInt16BitsToHalf(zig[ZigZag[i]]);
                        Idct(d);
                    }
                }

                if (comps == 3)
                {
                    var y = data[0];
                    var cb = data[1];
                    var cr = data[2];
                    for (int i = 0; i < 64; i++)
                    {
                        float s0 = y[i], s1 = cb[i], s2 = cr[i];
                        y[i] = s0 + 1.5747f * s2;
                        cb[i] = s0 - 0.1873f * s1 - 0.4682f * s2;
                        cr[i] = s0 + 1.8556f * s1;
                    }
                }

                for (int c = 0; c < comps; c++)
                {
                    var target = rowBlock[c];
                    var d = data[c];
                    for (int i = 0; i < 64; i++)
                        target[bx * 64 + i] = BitConverter.HalfToUInt16Bits((Half)d[i]);
                }
            }

            int rows = System.Math.Min(8, height - by * 8);
            for (int c = 0; c < comps; c++)
            {
                var source = rowBlock[c];
                var plane = planes[c];
                for (int yy = 0; yy < rows; yy++)
                {
                    int dst = plane.Rows[by * 8 + yy];
                    for (int x = 0; x < width; x++)
                    {
                        ushort bits = source[(x >> 3) * 64 + yy * 8 + (x & 7)];
                        if (toLinear != null)
                            bits = toLinear[bits];
                        BinaryPrimitives.WriteUInt16LittleEndian(raw.AsSpan(dst + x * 2), bits);
                    }
                }
            }
        }
        dcAt = dcBase + comps * blocks;

        for (int c = 0; c < comps; c++)
        {
            if (types[c] != ExrChannel.Float)
                continue;
            foreach (int dst in planes[c].Rows)
            {
                for (int x = width - 1; x >= 0; x--)
                {
                    float v = (float)BinaryPrimitives.ReadHalfLittleEndian(raw.AsSpan(dst + x * 2));
                    BinaryPrimitives.WriteSingleLittleEndian(raw.AsSpan(dst + x * 4), v);
                }
            }
        }
    }

    private static ushort[]? _toLinear;

    // the perceptual curve undone, a power of 2.2 up to one and an exponential above
    private static ushort[] ToLinear
    {
        get
        {
            var table = _toLinear;
            if (table != null)
                return table;
            table = new ushort[65536];
            float logBase = (float)System.Math.Pow(2.7182818, 2.2);
            for (int i = 1; i < 65536; i++)
            {
                if ((i & 0x7c00) == 0x7c00)
                    continue;
                float h = (float)BitConverter.UInt16BitsToHalf((ushort)i);
                float sign = h < 0 ? -1f : 1f;
                float magnitude = MathF.Abs(h);
                float linear = magnitude <= 1f
                    ? (float)System.Math.Pow(magnitude, 2.2f)
                    : (float)System.Math.Pow(logBase, magnitude - 1f);
                table[i] = BitConverter.HalfToUInt16Bits((Half)(sign * linear));
            }
            return _toLinear = table;
        }
    }
}
