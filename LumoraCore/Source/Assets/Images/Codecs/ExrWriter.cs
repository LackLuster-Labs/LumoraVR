// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Buffers.Binary;
using System.IO;
using System.IO.Compression;
using System.Text;

namespace Lumora.Core.Assets;

// half float RGB, ZIP packed 16 rows a block, lossless for the halves it is given
// what the importers write when they turn an HDR source into one of our own pictures - xlinka
public static class ExrWriter
{
    private const int Lines = 16;

    // RGBA half floats in, alpha dropped
    public static byte[] WriteHalfRgb(byte[] rgbaHalf, int width, int height)
    {
        if (width <= 0 || height <= 0 || rgbaHalf.LongLength < (long)width * height * 8)
            throw new ArgumentException("Picture buffer is smaller than its declared size", nameof(rgbaHalf));

        using var file = new MemoryStream();
        var header = new MemoryStream();
        Write(header, stackalloc byte[] { 0x76, 0x2F, 0x31, 0x01, 2, 0, 0, 0 });

        var channels = new MemoryStream();
        Span<byte> info = stackalloc byte[16];
        foreach (var name in new[] { "B", "G", "R" })
        {
            Write(channels, Encoding.ASCII.GetBytes(name));
            channels.WriteByte(0);
            info.Clear();
            BinaryPrimitives.WriteInt32LittleEndian(info, 1);
            BinaryPrimitives.WriteInt32LittleEndian(info.Slice(8), 1);
            BinaryPrimitives.WriteInt32LittleEndian(info.Slice(12), 1);
            Write(channels, info);
        }
        channels.WriteByte(0);
        Attribute(header, "channels", "chlist", channels.ToArray());
        Attribute(header, "compression", "compression", new byte[] { 3 });
        var window = new byte[16];
        BinaryPrimitives.WriteInt32LittleEndian(window.AsSpan(8), width - 1);
        BinaryPrimitives.WriteInt32LittleEndian(window.AsSpan(12), height - 1);
        Attribute(header, "dataWindow", "box2i", window);
        Attribute(header, "displayWindow", "box2i", window);
        Attribute(header, "lineOrder", "lineOrder", new byte[] { 0 });
        Attribute(header, "pixelAspectRatio", "float", BitConverter.GetBytes(1f));
        Attribute(header, "screenWindowCenter", "v2f", new byte[8]);
        Attribute(header, "screenWindowWidth", "float", BitConverter.GetBytes(1f));
        header.WriteByte(0);

        int chunks = (height + Lines - 1) / Lines;
        var blocks = new byte[chunks][];
        System.Threading.Tasks.Parallel.For(0, chunks, i => blocks[i] = Block(rgbaHalf, width, height, i * Lines));

        long at = header.Length + chunks * 8L;
        file.Write(header.GetBuffer(), 0, (int)header.Length);
        Span<byte> number = stackalloc byte[8];
        foreach (var block in blocks)
        {
            BinaryPrimitives.WriteUInt64LittleEndian(number, (ulong)at);
            file.Write(number);
            at += block.Length;
        }
        foreach (var block in blocks)
            file.Write(block, 0, block.Length);
        return file.ToArray();
    }

    private static void Write(Stream stream, ReadOnlySpan<byte> bytes) => stream.Write(bytes);

    private static void Attribute(Stream stream, string name, string type, byte[] value)
    {
        Write(stream, Encoding.ASCII.GetBytes(name));
        stream.WriteByte(0);
        Write(stream, Encoding.ASCII.GetBytes(type));
        stream.WriteByte(0);
        Span<byte> size = stackalloc byte[4];
        BinaryPrimitives.WriteInt32LittleEndian(size, value.Length);
        Write(stream, size);
        Write(stream, value);
    }

    // y, packed size, then B G R rows of the block, interleaved and delta coded before deflate like every ZIP block
    private static byte[] Block(byte[] rgbaHalf, int width, int height, int y0)
    {
        int rows = System.Math.Min(Lines, height - y0);
        var raw = new byte[rows * width * 6];
        int o = 0;
        for (int y = y0; y < y0 + rows; y++)
        {
            for (int c = 2; c >= 0; c--)
            {
                long at = (long)y * width * 8 + c * 2;
                for (int x = 0; x < width; x++, at += 8, o += 2)
                {
                    raw[o] = rgbaHalf[at];
                    raw[o + 1] = rgbaHalf[at + 1];
                }
            }
        }

        var split = new byte[raw.Length];
        int half = (raw.Length + 1) / 2;
        for (int i = 0, a = 0, b = half; i < raw.Length; i++)
        {
            if ((i & 1) == 0)
                split[a++] = raw[i];
            else
                split[b++] = raw[i];
        }
        for (int i = split.Length - 1; i > 0; i--)
            split[i] = (byte)(split[i] - split[i - 1] + 128);

        using var packed = new MemoryStream();
        using (var zip = new ZLibStream(packed, CompressionLevel.Optimal, leaveOpen: true))
            zip.Write(split, 0, split.Length);
        bool smaller = packed.Length < raw.Length;
        var payload = smaller ? packed.GetBuffer() : raw;
        int length = smaller ? (int)packed.Length : raw.Length;

        var block = new byte[8 + length];
        BinaryPrimitives.WriteInt32LittleEndian(block, y0);
        BinaryPrimitives.WriteInt32LittleEndian(block.AsSpan(4), length);
        Buffer.BlockCopy(payload, 0, block, 8, length);
        return block;
    }
}
