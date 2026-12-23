// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Buffers.Binary;
using System.IO.Compression;
using System.Security.Cryptography;
using Lumora.Core.Logging;

namespace Lumora.Core.Assets;

// what a reader asked for, every field of a fetched copy has to match it
public sealed record GpuRungExpect(string Id, string BaseHash, BlockFamily Family, TextureVariantId Target, TextureFormatKind Format,
    int Width, int Height, int Levels, long PlainBytes, bool HasAlpha, bool NormalMap);

// A READY GPU COPY ON THE WIRE
// one mip chain of blocks for one picture, one target and one format family, as BlockChainEncoder lays it out. our own
// header, never the renderer's format numbers or its cache blob, so it reads the same on every build and device
// little endian, 100 byte header then the payload:
//   0 magic LGPU, 4 container version, 6 encoder version, 8 family, 9 format, 10 intent bits (1 alpha, 2 normal map),
//   11 packing (0 stored, 1 brotli), 12 width, 16 height, 20 levels, 21 target version, 22 reserved, 24 target max size,
//   28 plain bytes, 32 stored bytes, 36 base hash (32 raw bytes), 68 sha256 of the plain blocks
// anything a reader doesn't know or didn't ask for is refused and the load makes its own -xlinka
public static class GpuRungFile
{
    private const uint Magic = 0x5550474C; // "LGPU" little-endian
    public const ushort ContainerVersion = 1;
    public const int HeaderBytes = 100;
    private const byte PackStored = 0;
    private const byte PackBrotli = 1;
    private const byte IntentAlpha = 1;
    private const byte IntentNormal = 2;

    // a 16384x8192 BC3 chain is 179 MB, nothing real gets near this
    public const long MaxPlainBytes = 256L * 1024 * 1024;
    public const int MaxEdge = 16384;

    private static byte FormatCode(TextureFormatKind format) => format switch
    {
        TextureFormatKind.BC1_RGB => 1,
        TextureFormatKind.BC3_RGBA => 2,
        TextureFormatKind.BC7_RGBA => 3,
        TextureFormatKind.ETC2_RGB8 => 4,
        TextureFormatKind.ETC2_RGBA8 => 5,
        _ => 0,
    };

    // the blob comes from PixelBuffers at its exact length, the caller hands it back once it's sent
    public static byte[] Write(GpuRungExpect rung, byte[] blocks)
    {
        if (blocks == null || blocks.LongLength != rung.PlainBytes || FormatCode(rung.Format) == 0)
            throw new ArgumentException($"{rung.Id}: blocks don't fit the layout");
        if (!TryHashBytes(rung.BaseHash, out var baseHash))
            throw new ArgumentException($"{rung.Id}: {rung.BaseHash} is not a content hash");

        var payload = (ReadOnlySpan<byte>)blocks;
        byte packing = PackStored;
        var packed = PixelBuffers.Rent(BrotliEncoder.GetMaxCompressedLength(blocks.Length));
        try
        {
            // same settings as the rgba rungs, decode is a few hundred MB a second and the copy goes down ~40% smaller
            if (BrotliEncoder.TryCompress(blocks, packed, out int written, quality: 5, window: 22) && written < blocks.Length)
            {
                payload = packed.AsSpan(0, written);
                packing = PackBrotli;
            }

            var blob = PixelBuffers.Rent(HeaderBytes + payload.Length);
            var header = blob.AsSpan(0, HeaderBytes);
            header.Clear();
            BinaryPrimitives.WriteUInt32LittleEndian(header, Magic);
            BinaryPrimitives.WriteUInt16LittleEndian(header.Slice(4), ContainerVersion);
            BinaryPrimitives.WriteUInt16LittleEndian(header.Slice(6), (ushort)BlockChainEncoder.Version);
            header[8] = (byte)rung.Family;
            header[9] = FormatCode(rung.Format);
            header[10] = (byte)((rung.HasAlpha ? IntentAlpha : 0) | (rung.NormalMap ? IntentNormal : 0));
            header[11] = packing;
            BinaryPrimitives.WriteInt32LittleEndian(header.Slice(12), rung.Width);
            BinaryPrimitives.WriteInt32LittleEndian(header.Slice(16), rung.Height);
            header[20] = (byte)rung.Levels;
            header[21] = (byte)rung.Target.Version;
            BinaryPrimitives.WriteInt32LittleEndian(header.Slice(24), rung.Target.MaxSize);
            BinaryPrimitives.WriteInt32LittleEndian(header.Slice(28), blocks.Length);
            BinaryPrimitives.WriteInt32LittleEndian(header.Slice(32), payload.Length);
            baseHash.CopyTo(header.Slice(36));
            SHA256.HashData(blocks, header.Slice(68, 32));
            payload.CopyTo(blob.AsSpan(HeaderBytes));
            return blob;
        }
        finally
        {
            PixelBuffers.Return(packed);
        }
    }

    // the plain blocks from PixelBuffers at exactly PlainBytes, the caller hands them back. null with the reason logged
    // when anything is off
    public static byte[]? Read(byte[]? blob, GpuRungExpect expect)
    {
        var why = Check(blob, expect);
        if (why != null)
        {
            Logger.Warn($"GpuRungFile: the ready copy {expect.Id} of {Short(expect.BaseHash)} is refused, {why}");
            return null;
        }

        var header = blob!.AsSpan(0, HeaderBytes);
        int plain = BinaryPrimitives.ReadInt32LittleEndian(header.Slice(28));
        int stored = BinaryPrimitives.ReadInt32LittleEndian(header.Slice(32));
        var payload = blob.AsSpan(HeaderBytes, stored);
        var blocks = PixelBuffers.Rent(plain);
        bool good = false;
        try
        {
            if (header[11] == PackStored)
                payload.CopyTo(blocks);
            else if (!BrotliDecoder.TryDecompress(payload, blocks, out int written) || written != plain)
                return Refuse(expect, "its payload does not unpack to its length");

            Span<byte> sum = stackalloc byte[32];
            SHA256.HashData(blocks, sum);
            if (!sum.SequenceEqual(header.Slice(68, 32)))
                return Refuse(expect, "the checksum of its blocks does not match");
            good = true;
            return blocks;
        }
        catch (Exception ex)
        {
            return Refuse(expect, ex.Message);
        }
        finally
        {
            if (!good)
                PixelBuffers.Return(blocks);
        }
    }

    // null when the header is what the reader asked for, else why not
    public static string? Check(byte[]? blob, GpuRungExpect expect)
    {
        if (blob == null || blob.Length < HeaderBytes)
            return "it is shorter than its header";
        var header = blob.AsSpan(0, HeaderBytes);
        if (BinaryPrimitives.ReadUInt32LittleEndian(header) != Magic)
            return "it is not a ready copy";
        if (BinaryPrimitives.ReadUInt16LittleEndian(header.Slice(4)) != ContainerVersion)
            return $"container version {BinaryPrimitives.ReadUInt16LittleEndian(header.Slice(4))} is not one this build reads";
        if (BinaryPrimitives.ReadUInt16LittleEndian(header.Slice(6)) != BlockChainEncoder.Version)
            return $"it was made by encoder {BinaryPrimitives.ReadUInt16LittleEndian(header.Slice(6))}, this build makes {BlockChainEncoder.Version}";
        if (header[8] != (byte)expect.Family || header[9] != FormatCode(expect.Format) || FormatCode(expect.Format) == 0)
            return "its format is not the one this machine would make";
        if (header[10] != (byte)((expect.HasAlpha ? IntentAlpha : 0) | (expect.NormalMap ? IntentNormal : 0)))
            return "it was made for another alpha or normal map use";
        if (header[11] != PackStored && header[11] != PackBrotli)
            return "its packing is unknown";

        int width = BinaryPrimitives.ReadInt32LittleEndian(header.Slice(12));
        int height = BinaryPrimitives.ReadInt32LittleEndian(header.Slice(16));
        if (width != expect.Width || height != expect.Height || width <= 0 || height <= 0 || width > MaxEdge || height > MaxEdge)
            return $"it is {width}x{height}, the picture wants {expect.Width}x{expect.Height}";
        if (header[20] != expect.Levels || expect.Levels != TextureMetadata.FullMipCount(width, height))
            return $"it holds {header[20]} levels, the picture wants {expect.Levels}";
        if (header[21] != expect.Target.Version || BinaryPrimitives.ReadInt32LittleEndian(header.Slice(24)) != expect.Target.MaxSize
            || header[22] != 0 || header[23] != 0)
            return "it was made from another rung of the picture";

        long plain = BinaryPrimitives.ReadInt32LittleEndian(header.Slice(28));
        long stored = BinaryPrimitives.ReadInt32LittleEndian(header.Slice(32));
        if (plain != expect.PlainBytes || plain <= 0 || plain > MaxPlainBytes)
            return $"it says {plain} bytes of blocks, the layout is {expect.PlainBytes}";
        if (stored <= 0 || stored != blob.LongLength - HeaderBytes || (header[11] == PackStored && stored != plain))
            return "its length does not match its header";
        if (!TryHashBytes(expect.BaseHash, out var baseHash) || !header.Slice(36, 32).SequenceEqual(baseHash))
            return "it names another picture";
        return null;
    }

    private static byte[]? Refuse(GpuRungExpect expect, string why)
    {
        Logger.Warn($"GpuRungFile: the ready copy {expect.Id} of {Short(expect.BaseHash)} is refused, {why}");
        return null;
    }

    private static bool TryHashBytes(string hash, out byte[] bytes)
    {
        bytes = Array.Empty<byte>();
        if (hash == null || hash.Length != 64)
            return false;
        try
        {
            bytes = Convert.FromHexString(hash);
            return true;
        }
        catch (FormatException)
        {
            return false;
        }
    }

    private static string Short(string hash) => hash != null && hash.Length > 12 ? hash.Substring(0, 12) : hash ?? "?";
}
