// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Buffers.Binary;
using System.IO.Compression;
using System.Threading.Tasks;
using Lumora.Core.Math;

namespace Lumora.Core.Assets;

// A volume texture as the asset store keeps it, ".lvol". Little endian throughout:
//
//   0  4  "LVOL"
//   4  1  version, 1
//   5  1  texel format: 0 four bytes a texel (0..1), 1 four half floats a texel
//   6  1  flags: bit 0 the texels are colours in sRGB (an imported grade, a picture's slices); clear for linear data
//   7  1  packing: 0 the texels as they are, 1 Brotli, 2 Brotli over each byte minus the same byte of the texel
//         before it along x (smooth fields pack far smaller that way)
//   8  4  width
//  12  4  height
//  16  4  depth
//  20  8  bytes the texels take unpacked: width * height * depth * texel size, a check against the header
//  28  4  reserved, 0
//  32 ..  the texels: slice 0 first, each slice's rows top-down, each row left to right, channels r g b a
//
// Only the full-size level is stored; whoever loads it makes its own mips. The store names the file by the hash of
// these bytes, so the same volume saved twice is one file. -xlinka
public static class VolumeTextureFile
{
    public const string Extension = ".lvol";

    private const int HeaderSize = 32;
    private const byte Version = 1;

    private const byte Unpacked = 0;
    private const byte Brotli = 1;
    private const byte BrotliDelta = 2;

    public static bool IsVolumeFile(ReadOnlySpan<byte> head)
        => head.Length >= 4 && head[0] == (byte)'L' && head[1] == (byte)'V' && head[2] == (byte)'O' && head[3] == (byte)'L';

    // the smallest of the three packings
    public static byte[] Encode(VolumeTexels texels, bool srgb, int quality = 6)
    {
        if (texels == null)
            throw new ArgumentNullException(nameof(texels));
        var raw = texels.LevelBytes(0);
        byte packing = Unpacked;
        byte[]? packed = null;
        int packedLength = raw.Length;

        var brotli = TryBrotli(raw, quality);
        if (brotli != null && brotli.Value.Length < packedLength)
        {
            packing = Brotli;
            packed = brotli.Value.Bytes;
            packedLength = brotli.Value.Length;
        }
        var delta = raw.ToArray();
        Difference(delta, texels.Width, texels.BytesPerTexel);
        var deltaBrotli = TryBrotli(delta, quality);
        if (deltaBrotli != null && deltaBrotli.Value.Length < packedLength)
        {
            packing = BrotliDelta;
            packed = deltaBrotli.Value.Bytes;
            packedLength = deltaBrotli.Value.Length;
        }

        var file = new byte[HeaderSize + packedLength];
        var header = file.AsSpan(0, HeaderSize);
        header[0] = (byte)'L';
        header[1] = (byte)'V';
        header[2] = (byte)'O';
        header[3] = (byte)'L';
        header[4] = Version;
        header[5] = texels.Format == VolumeTexelFormat.RgbaHalf ? (byte)1 : (byte)0;
        header[6] = srgb ? (byte)1 : (byte)0;
        header[7] = packing;
        BinaryPrimitives.WriteInt32LittleEndian(header.Slice(8), texels.Width);
        BinaryPrimitives.WriteInt32LittleEndian(header.Slice(12), texels.Height);
        BinaryPrimitives.WriteInt32LittleEndian(header.Slice(16), texels.Depth);
        BinaryPrimitives.WriteInt64LittleEndian(header.Slice(20), raw.Length);
        if (packed == null)
            raw.CopyTo(file.AsSpan(HeaderSize));
        else
            packed.AsSpan(0, packedLength).CopyTo(file.AsSpan(HeaderSize));
        return file;
    }

    // a peers file is read by the headers numbers only, a body that unpacks past them is refused and never grown into
    public static bool TryDecode(ReadOnlySpan<byte> file, out VolumeTexels? texels, out bool srgb, out string problem)
    {
        texels = null;
        srgb = false;
        if (file.Length < HeaderSize || !IsVolumeFile(file))
        {
            problem = "not a volume texture file";
            return false;
        }
        if (file[4] != Version)
        {
            problem = $"volume texture version {file[4]} is newer than this reader";
            return false;
        }
        if (file[5] > 1)
        {
            problem = $"unknown texel format {file[5]}";
            return false;
        }
        var format = file[5] == 1 ? VolumeTexelFormat.RgbaHalf : VolumeTexelFormat.Rgba8;
        srgb = (file[6] & 1) != 0;
        byte packing = file[7];
        int width = BinaryPrimitives.ReadInt32LittleEndian(file.Slice(8));
        int height = BinaryPrimitives.ReadInt32LittleEndian(file.Slice(12));
        int depth = BinaryPrimitives.ReadInt32LittleEndian(file.Slice(16));
        long length = BinaryPrimitives.ReadInt64LittleEndian(file.Slice(20));
        if (!VolumeTexels.Fits(width, height, depth))
        {
            problem = $"a {width}x{height}x{depth} volume is past what is read";
            return false;
        }
        long expected = (long)width * height * depth * VolumeTexels.BytesPer(format);
        if (length != expected)
        {
            problem = $"the header says {length} bytes of texels where {width}x{height}x{depth} {format} takes {expected}";
            return false;
        }

        var body = file.Slice(HeaderSize);
        var level = new byte[expected];
        switch (packing)
        {
            case Unpacked:
                if (body.Length != expected)
                {
                    problem = $"holds {body.Length} bytes of texels, its size needs {expected}";
                    return false;
                }
                body.CopyTo(level);
                break;
            case Brotli:
            case BrotliDelta:
                if (!BrotliDecoder.TryDecompress(body, level, out int written) || written != expected)
                {
                    problem = "the packed texels do not unpack to the size the header gives";
                    return false;
                }
                if (packing == BrotliDelta)
                    Accumulate(level, width, VolumeTexels.BytesPer(format));
                break;
            default:
                problem = $"unknown packing {packing}";
                return false;
        }
        texels = VolumeTexels.Create(width, height, depth, format, level);
        problem = string.Empty;
        return true;
    }

    // saves into this machine's store as a local:// address peers can request and a save uploads like any file
    public static async Task<Uri?> SaveAsync(LocalDB db, VolumeTexels texels, bool srgb)
    {
        var bytes = await Task.Run(() => Encode(texels, srgb)).ConfigureAwait(false);
        var address = await db.SaveAssetAsync(bytes, Extension).ConfigureAwait(false);
        return string.IsNullOrEmpty(address) ? null : new Uri(address);
    }

    private static (byte[] Bytes, int Length)? TryBrotli(ReadOnlySpan<byte> source, int quality)
    {
        var destination = new byte[BrotliEncoder.GetMaxCompressedLength(source.Length)];
        return BrotliEncoder.TryCompress(source, destination, out int written, quality, 22) ? (destination, written) : null;
    }

    // walk each row from its far end so every byte subtracts the previous texel's byte before that one gets overwritten
    private static void Difference(byte[] data, int width, int texel)
    {
        int row = width * texel;
        for (int start = 0; start < data.Length; start += row)
        {
            for (int i = start + row - 1; i >= start + texel; i--)
                data[i] = (byte)(data[i] - data[i - texel]);
        }
    }

    private static void Accumulate(byte[] data, int width, int texel)
    {
        int row = width * texel;
        for (int start = 0; start < data.Length; start += row)
        {
            for (int i = start + texel; i < start + row; i++)
                data[i] = (byte)(data[i] + data[i - texel]);
        }
    }
}
