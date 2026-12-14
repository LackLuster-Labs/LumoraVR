// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;

namespace Lumora.Core.Assets;

// PIZ blocks, a bitmap of the values used, huffman, then a haar wavelet per channel undone level by level - xlinka
internal static class ExrPiz
{
    private const int BitmapSize = 65536 >> 3;

    public static byte[] Decode(ReadOnlySpan<byte> packed, int rawSize, ExrBox range, IReadOnlyList<ExrChannel> channels)
    {
        var raw = new byte[rawSize];
        if (packed.Length == 0)
            return raw;

        int count = channels.Count;
        var start = new int[count];
        var nx = new int[count];
        var ny = new int[count];
        var size = new int[count];
        int total = 0;
        for (int c = 0; c < count; c++)
        {
            var channel = channels[c];
            start[c] = total;
            nx[c] = ExrBox.Samples(channel.XSampling, range.MinX, range.MaxX);
            ny[c] = ExrBox.Samples(channel.YSampling, range.MinY, range.MaxY);
            size[c] = channel.Bytes / 2;
            total += nx[c] * ny[c] * size[c];
        }
        if (total * 2L != rawSize)
            throw new InvalidDataException("PIZ block size does not match its channels");

        if (packed.Length < 4)
            throw new InvalidDataException("PIZ block is cut short");
        int minNonZero = BinaryPrimitives.ReadUInt16LittleEndian(packed);
        int maxNonZero = BinaryPrimitives.ReadUInt16LittleEndian(packed.Slice(2));
        int at = 4;
        if (maxNonZero >= BitmapSize)
            throw new InvalidDataException("PIZ bitmap is out of range");
        var bitmap = new byte[BitmapSize];
        if (minNonZero <= maxNonZero)
        {
            int length = maxNonZero - minNonZero + 1;
            if (at + length > packed.Length)
                throw new InvalidDataException("PIZ bitmap is cut short");
            packed.Slice(at, length).CopyTo(bitmap.AsSpan(minNonZero));
            at += length;
        }
        var lut = new ushort[65536];
        ushort maxValue = ReverseLut(bitmap, lut);

        if (at + 4 > packed.Length)
            throw new InvalidDataException("PIZ block is cut short");
        int huffmanLength = BinaryPrimitives.ReadInt32LittleEndian(packed.Slice(at));
        at += 4;
        if (huffmanLength < 0 || at + huffmanLength > packed.Length)
            throw new InvalidDataException("PIZ huffman length runs past the block");

        var values = new ushort[total];
        ExrHuffman.Decode(packed.Slice(at, huffmanLength), values);

        for (int c = 0; c < count; c++)
            for (int j = 0; j < size[c]; j++)
                Wavelet(values, start[c] + j, nx[c], size[c], ny[c], nx[c] * size[c], maxValue);

        for (int i = 0; i < values.Length; i++)
            values[i] = lut[values[i]];

        var cursor = (int[])start.Clone();
        int o = 0;
        for (int y = range.MinY; y <= range.MaxY; y++)
        {
            for (int c = 0; c < count; c++)
            {
                if (ExrBox.Mod(y, channels[c].YSampling) != 0)
                    continue;
                int n = nx[c] * size[c];
                for (int i = 0; i < n; i++, o += 2)
                    BinaryPrimitives.WriteUInt16LittleEndian(raw.AsSpan(o), values[cursor[c]++]);
            }
        }
        return raw;
    }

    // the values the block uses, packed down to 0..n, n returned
    private static ushort ReverseLut(byte[] bitmap, ushort[] lut)
    {
        int k = 0;
        for (int i = 0; i < 65536; i++)
        {
            if (i == 0 || (bitmap[i >> 3] & (1 << (i & 7))) != 0)
                lut[k++] = (ushort)i;
        }
        int n = k - 1;
        while (k < 65536)
            lut[k++] = 0;
        return (ushort)n;
    }

    private static void Undo14(ushort l, ushort h, out ushort a, out ushort b)
    {
        int hi = (short)h;
        int ai = (short)l + (hi & 1) + (hi >> 1);
        a = (ushort)(short)ai;
        b = (ushort)(short)(ai - hi);
    }

    private static void Undo16(ushort l, ushort h, out ushort a, out ushort b)
    {
        int m = l;
        int d = h;
        int bb = (m - (d >> 1)) & 0xFFFF;
        int aa = (d + bb - 0x8000) & 0xFFFF;
        b = (ushort)bb;
        a = (ushort)aa;
    }

    // 14 bit sums when every value fits, modulo 16 bit otherwise, same choice the writer made from the same maximum
    private static void Wavelet(ushort[] v, int origin, int nx, int ox, int ny, int oy, ushort maxValue)
    {
        bool narrow = maxValue < (1 << 14);
        int n = nx > ny ? ny : nx;
        int p = 1;
        while (p <= n)
            p <<= 1;
        p >>= 1;
        int p2 = p;
        p >>= 1;

        while (p >= 1)
        {
            int py = origin;
            int ey = origin + oy * (ny - p2);
            int oy1 = oy * p, oy2 = oy * p2, ox1 = ox * p, ox2 = ox * p2;
            ushort i00, i01, i10, i11;

            for (; py <= ey; py += oy2)
            {
                int px = py;
                int ex = py + ox * (nx - p2);
                for (; px <= ex; px += ox2)
                {
                    int p01 = px + ox1;
                    int p10 = px + oy1;
                    int p11 = p10 + ox1;
                    if (narrow)
                    {
                        Undo14(v[px], v[p10], out i00, out i10);
                        Undo14(v[p01], v[p11], out i01, out i11);
                        Undo14(i00, i01, out v[px], out v[p01]);
                        Undo14(i10, i11, out v[p10], out v[p11]);
                    }
                    else
                    {
                        Undo16(v[px], v[p10], out i00, out i10);
                        Undo16(v[p01], v[p11], out i01, out i11);
                        Undo16(i00, i01, out v[px], out v[p01]);
                        Undo16(i10, i11, out v[p10], out v[p11]);
                    }
                }

                if ((nx & p) != 0)
                {
                    int p10 = px + oy1;
                    if (narrow)
                        Undo14(v[px], v[p10], out i00, out v[p10]);
                    else
                        Undo16(v[px], v[p10], out i00, out v[p10]);
                    v[px] = i00;
                }
            }

            if ((ny & p) != 0)
            {
                int px = py;
                int ex = py + ox * (nx - p2);
                for (; px <= ex; px += ox2)
                {
                    int p01 = px + ox1;
                    if (narrow)
                        Undo14(v[px], v[p01], out i00, out v[p01]);
                    else
                        Undo16(v[px], v[p01], out i00, out v[p01]);
                    v[px] = i00;
                }
            }

            p2 = p;
            p >>= 1;
        }
    }
}
