// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;

namespace Lumora.Core.Assets;

// the two fixed-rate lossy kinds, B44 4x4 half blocks and PXR24 floats cut to 24 bits then deflated - xlinka
internal static class ExrBlocks
{
    public static byte[] DecodeB44(ReadOnlySpan<byte> packed, int rawSize, ExrBox range, IReadOnlyList<ExrChannel> channels)
    {
        int count = channels.Count;
        var start = new int[count];
        var nx = new int[count];
        var ny = new int[count];
        var size = new int[count];
        int total = 0;
        for (int c = 0; c < count; c++)
        {
            start[c] = total;
            nx[c] = ExrBox.Samples(channels[c].XSampling, range.MinX, range.MaxX);
            ny[c] = ExrBox.Samples(channels[c].YSampling, range.MinY, range.MaxY);
            size[c] = channels[c].Bytes / 2;
            total += nx[c] * ny[c] * size[c];
        }
        if (total * 2L != rawSize)
            throw new InvalidDataException("B44 block size does not match its channels");

        var values = new ushort[total];
        Span<ushort> s = stackalloc ushort[16];
        int at = 0;
        for (int c = 0; c < count; c++)
        {
            if (channels[c].Type != ExrChannel.Half)
            {
                int n = nx[c] * ny[c] * size[c];
                if (at + n * 2L > packed.Length)
                    throw new InvalidDataException("B44 block is cut short");
                for (int i = 0; i < n; i++, at += 2)
                    values[start[c] + i] = BinaryPrimitives.ReadUInt16LittleEndian(packed.Slice(at));
                continue;
            }

            for (int y = 0; y < ny[c]; y += 4)
            {
                for (int x = 0; x < nx[c]; x += 4)
                {
                    if (at + 3 > packed.Length)
                        throw new InvalidDataException("B44 block is cut short");
                    if (packed[at + 2] == 0xfc)
                    {
                        Flat(packed.Slice(at, 3), s);
                        at += 3;
                    }
                    else
                    {
                        if (at + 14 > packed.Length)
                            throw new InvalidDataException("B44 block is cut short");
                        Block(packed.Slice(at, 14), s);
                        at += 14;
                    }
                    if (channels[c].Linear)
                    {
                        var table = ExpTable;
                        for (int i = 0; i < 16; i++)
                            s[i] = table[s[i]];
                    }
                    int width = System.Math.Min(4, nx[c] - x);
                    int height = System.Math.Min(4, ny[c] - y);
                    for (int row = 0; row < height; row++)
                        for (int col = 0; col < width; col++)
                            values[start[c] + (y + row) * nx[c] + x + col] = s[row * 4 + col];
                }
            }
        }

        var raw = new byte[rawSize];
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

    // one value then fifteen 6 bit steps scaled by a shared shift, all in the sign-flipped ordering
    private static void Block(ReadOnlySpan<byte> b, Span<ushort> s)
    {
        s[0] = (ushort)(b[0] << 8 | b[1]);
        int shift = b[2] >> 2;
        int bias = 0x20 << shift;

        s[4] = (ushort)(s[0] + ((((b[2] << 4) | (b[3] >> 4)) & 0x3f) << shift) - bias);
        s[8] = (ushort)(s[4] + ((((b[3] << 2) | (b[4] >> 6)) & 0x3f) << shift) - bias);
        s[12] = (ushort)(s[8] + ((b[4] & 0x3f) << shift) - bias);

        s[1] = (ushort)(s[0] + ((b[5] >> 2) << shift) - bias);
        s[5] = (ushort)(s[4] + ((((b[5] << 4) | (b[6] >> 4)) & 0x3f) << shift) - bias);
        s[9] = (ushort)(s[8] + ((((b[6] << 2) | (b[7] >> 6)) & 0x3f) << shift) - bias);
        s[13] = (ushort)(s[12] + ((b[7] & 0x3f) << shift) - bias);

        s[2] = (ushort)(s[1] + ((b[8] >> 2) << shift) - bias);
        s[6] = (ushort)(s[5] + ((((b[8] << 4) | (b[9] >> 4)) & 0x3f) << shift) - bias);
        s[10] = (ushort)(s[9] + ((((b[9] << 2) | (b[10] >> 6)) & 0x3f) << shift) - bias);
        s[14] = (ushort)(s[13] + ((b[10] & 0x3f) << shift) - bias);

        s[3] = (ushort)(s[2] + ((b[11] >> 2) << shift) - bias);
        s[7] = (ushort)(s[6] + ((((b[11] << 4) | (b[12] >> 4)) & 0x3f) << shift) - bias);
        s[11] = (ushort)(s[10] + ((((b[12] << 2) | (b[13] >> 6)) & 0x3f) << shift) - bias);
        s[15] = (ushort)(s[14] + ((b[13] & 0x3f) << shift) - bias);

        for (int i = 0; i < 16; i++)
            s[i] = Unflip(s[i]);
    }

    private static void Flat(ReadOnlySpan<byte> b, Span<ushort> s)
    {
        ushort v = Unflip((ushort)(b[0] << 8 | b[1]));
        for (int i = 0; i < 16; i++)
            s[i] = v;
    }

    private static ushort Unflip(ushort v) => (v & 0x8000) != 0 ? (ushort)(v & 0x7fff) : (ushort)~v;

    private static ushort[]? _expTable;

    // channels marked perceptually linear were stored as log, 8 ln x, this undoes it
    private static ushort[] ExpTable
    {
        get
        {
            var table = _expTable;
            if (table != null)
                return table;
            table = new ushort[65536];
            float limit = 8f * MathF.Log((float)Half.MaxValue);
            for (int i = 0; i < 65536; i++)
            {
                var h = BitConverter.UInt16BitsToHalf((ushort)i);
                float v = (float)h;
                Half result;
                if (!float.IsFinite(v))
                    result = (Half)0f;
                else if (v >= limit)
                    result = Half.MaxValue;
                else
                    result = (Half)MathF.Exp(v / 8f);
                table[i] = BitConverter.HalfToUInt16Bits(result);
            }
            return _expTable = table;
        }
    }

    public static byte[] DecodePxr24(byte[] packed, int offset, int length, int rawSize, ExrBox range, IReadOnlyList<ExrChannel> channels)
    {
        long expected = 0;
        for (int y = range.MinY; y <= range.MaxY; y++)
        {
            foreach (var channel in channels)
            {
                if (ExrBox.Mod(y, channel.YSampling) != 0)
                    continue;
                expected += (long)ExrBox.Samples(channel.XSampling, range.MinX, range.MaxX) * (channel.Type == ExrChannel.Half ? 2 : channel.Type == ExrChannel.Float ? 3 : 4);
            }
        }
        var packedBytes = ExrDecoder.Inflate(packed, offset, length, (int)expected);

        var raw = new byte[rawSize];
        int read = 0;
        int o = 0;
        for (int y = range.MinY; y <= range.MaxY; y++)
        {
            foreach (var channel in channels)
            {
                if (ExrBox.Mod(y, channel.YSampling) != 0)
                    continue;
                int n = ExrBox.Samples(channel.XSampling, range.MinX, range.MaxX);
                uint pixel = 0;
                switch (channel.Type)
                {
                    case ExrChannel.UInt:
                        {
                            int p0 = read, p1 = p0 + n, p2 = p1 + n, p3 = p2 + n;
                            read = p3 + n;
                            for (int j = 0; j < n; j++, o += 4)
                            {
                                uint diff = (uint)(packedBytes[p0 + j] << 24 | packedBytes[p1 + j] << 16 | packedBytes[p2 + j] << 8 | packedBytes[p3 + j]);
                                pixel += diff;
                                BinaryPrimitives.WriteUInt32LittleEndian(raw.AsSpan(o), pixel);
                            }
                            break;
                        }
                    case ExrChannel.Half:
                        {
                            int p0 = read, p1 = p0 + n;
                            read = p1 + n;
                            for (int j = 0; j < n; j++, o += 2)
                            {
                                uint diff = (uint)(packedBytes[p0 + j] << 8 | packedBytes[p1 + j]);
                                pixel += diff;
                                BinaryPrimitives.WriteUInt16LittleEndian(raw.AsSpan(o), (ushort)pixel);
                            }
                            break;
                        }
                    default:
                        {
                            int p0 = read, p1 = p0 + n, p2 = p1 + n;
                            read = p2 + n;
                            for (int j = 0; j < n; j++, o += 4)
                            {
                                uint diff = (uint)(packedBytes[p0 + j] << 24 | packedBytes[p1 + j] << 16 | packedBytes[p2 + j] << 8);
                                pixel += diff;
                                BinaryPrimitives.WriteUInt32LittleEndian(raw.AsSpan(o), pixel);
                            }
                            break;
                        }
                }
            }
        }
        return raw;
    }
}
