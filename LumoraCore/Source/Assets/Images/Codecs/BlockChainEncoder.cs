// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;

namespace Lumora.Core.Assets;

// which format rule a machine's own encode follows. Bc = BC1 opaque, BC3 with alpha, BC7 for opaque up to 1024x1024,
// so only a device with BC7 too. Etc2 = ETC2 RGB opaque, ETC2 RGBA with alpha
public enum BlockFamily : byte
{
    None = 0,
    Bc = 1,
    Etc2 = 2,
}

// THE BLOCK CHAIN AN UPLOAD MAKES
// rgba pixels to a whole mip chain of blocks. the renderer's upload and the ready copies a save sends up both come
// through here, so a copy made on one machine is byte for byte what the next machine would make for itself. change what
// comes out for the same pixels (encoders, the halving, the format rule) and Version goes up with it, or every stale
// copy out there gets served as current -xlinka
public static class BlockChainEncoder
{
    public const int Version = 1;

    public static TextureFormatKind FormatFor(bool mobile, bool bptc, bool hasAlpha, int width, int height)
    {
        if (mobile)
            return hasAlpha ? TextureFormatKind.ETC2_RGBA8 : TextureFormatKind.ETC2_RGB8;
        if (hasAlpha)
            return TextureFormatKind.BC3_RGBA;
        // bc3 is bc1 colour plus an alpha block, so an opaque picture spends those bytes on bc7 colour where the card has
        // it. capped so a big avatar texture doesn't double
        return bptc && (long)width * height <= 1024 * 1024 ? TextureFormatKind.BC7_RGBA : TextureFormatKind.BC1_RGB;
    }

    public static TextureFormatKind FormatFor(BlockFamily family, bool hasAlpha, int width, int height) =>
        family switch
        {
            BlockFamily.Bc => FormatFor(false, true, hasAlpha, width, height),
            BlockFamily.Etc2 => FormatFor(true, false, hasAlpha, width, height),
            _ => TextureFormatKind.Unknown,
        };

    // what the upload takes straight from the pixels: whole blocks only, the base level whole, a chain to 1x1 whole too.
    // anything else goes the slow picture path on the renderer and never gets a ready copy
    public static bool CanEncode(byte[][] levels, int width, int height, bool generateMipmaps, out bool mipmaps)
    {
        mipmaps = false;
        if (width < 4 || height < 4 || (width & 3) != 0 || (height & 3) != 0)
            return false;
        if (levels == null || levels.Length == 0 || levels[0] == null || levels[0].LongLength < (long)width * height * 4)
            return false;

        int full = TextureMetadata.FullMipCount(width, height);
        bool chain = levels.Length > 1 && levels.Length == full;
        mipmaps = chain || generateMipmaps || levels.Length > 1;
        if (chain)
        {
            for (int level = 0; level < full; level++)
            {
                if (levels[level] == null
                    || levels[level].LongLength < (long)System.Math.Max(1, width >> level) * System.Math.Max(1, height >> level) * 4)
                    return false;
            }
        }
        return true;
    }

    // offset of each level, the total last. levels padded to whole blocks down to 1x1, how the renderer's picture holds them
    public static long[] Layout(int width, int height, bool mipmaps, TextureFormatKind format)
    {
        int blockBytes = format.BlockBytes();
        if (blockBytes <= 0 || width <= 0 || height <= 0)
            throw new ArgumentException($"{format} {width}x{height} has no block layout");
        int levels = mipmaps ? TextureMetadata.FullMipCount(width, height) : 1;
        var layout = new long[levels + 1];
        for (int level = 0; level < levels; level++)
        {
            layout[level + 1] = layout[level] + (long)BlockCompressor.BlocksAcross(System.Math.Max(1, width >> level))
                * BlockCompressor.BlocksAcross(System.Math.Max(1, height >> level)) * blockBytes;
        }
        return layout;
    }

    // levels = a whole chain to 1x1 used as is, or the base with the rest halved from it. destination holds the layout's
    // total and every byte of it gets written. serial keeps every row on the calling thread, same bytes
    public static void EncodeChain(byte[][] levels, int width, int height, bool mipmaps, TextureFormatKind format, bool perceptual,
        long[] layout, byte[] destination, bool serial = false)
    {
        int full = TextureMetadata.FullMipCount(width, height);
        bool chain = levels.Length > 1 && levels.Length == full;
        int count = layout.Length - 1;

        // made levels take turns in one buffer, each is read once for the next level and its blocks. rented, a
        // fresh one per picture was a third of its pixels again in large garbage - xlinka
        // exact size from PixelBuffers, the shared pool rounded a 4k one up to 32 MB and let it go on its own clock
        byte[]? made = null;
        int firstBytes = System.Math.Max(1, width >> 1) * System.Math.Max(1, height >> 1) * 4;
        if (mipmaps && !chain && count > 1)
            made = PixelBuffers.Rent(firstBytes + System.Math.Max(1, width >> 2) * System.Math.Max(1, height >> 2) * 4);
        try
        {
            byte[] source = levels[0];
            int sourceOffset = 0;
            for (int level = 0; level < count; level++)
            {
                int levelWidth = System.Math.Max(1, width >> level);
                int levelHeight = System.Math.Max(1, height >> level);
                if (level > 0 && chain)
                {
                    source = levels[level];
                    sourceOffset = 0;
                }
                else if (level > 0)
                {
                    int into = (level & 1) == 1 ? 0 : firstBytes;
                    HalveRgba(source, sourceOffset, System.Math.Max(1, width >> (level - 1)), System.Math.Max(1, height >> (level - 1)), made!, into);
                    source = made!;
                    sourceOffset = into;
                }
                EncodeLevel(format, source, sourceOffset, levelWidth, levelHeight, perceptual, destination, (int)layout[level], serial);
            }
        }
        finally
        {
            PixelBuffers.Return(made);
        }
    }

    public static void EncodeLevel(TextureFormatKind format, byte[] source, int sourceOffset, int width, int height, bool perceptual,
        byte[] destination, int destinationOffset, bool serial = false)
    {
        switch (format)
        {
            case TextureFormatKind.ETC2_RGB8:
                Etc2Compressor.EncodeLevel(source, sourceOffset, width, height, Etc2Compressor.Format.Etc2Rgb, destination, destinationOffset, serial);
                return;
            case TextureFormatKind.ETC2_RGBA8:
                Etc2Compressor.EncodeLevel(source, sourceOffset, width, height, Etc2Compressor.Format.Etc2Rgba, destination, destinationOffset, serial);
                return;
            case TextureFormatKind.BC7_RGBA:
                BlockCompressor.EncodeLevel(source, sourceOffset, width, height, BlockCompressor.Format.Bc7Opaque, perceptual, destination, destinationOffset, serial);
                return;
            case TextureFormatKind.BC3_RGBA:
                BlockCompressor.EncodeLevel(source, sourceOffset, width, height, BlockCompressor.Format.Bc3, perceptual, destination, destinationOffset, serial);
                return;
            case TextureFormatKind.BC1_RGB:
                BlockCompressor.EncodeLevel(source, sourceOffset, width, height, BlockCompressor.Format.Bc1, perceptual, destination, destinationOffset, serial);
                return;
            default:
                throw new ArgumentOutOfRangeException(nameof(format), format, "no CPU encoder for this format");
        }
    }

    // Image.generate_mipmaps for RGBA8 byte for byte, each texel the rounded mean of a 2x2 box, an odd last row or
    // column left out and a one-texel edge read twice
    public static void HalveRgba(byte[] source, int sourceOffset, int width, int height, byte[] destination, int destinationOffset)
    {
        int halfWidth = System.Math.Max(width >> 1, 1);
        int halfHeight = System.Math.Max(height >> 1, 1);
        int right = width == 1 ? 0 : 4;
        int down = height == 1 ? 0 : width * 4;
        for (int y = 0; y < halfHeight; y++)
        {
            int up = sourceOffset + y * 2 * down;
            int below = up + down;
            int at = destinationOffset + y * halfWidth * 4;
            for (int x = 0; x < halfWidth; x++)
            {
                for (int c = 0; c < 4; c++)
                    destination[at + c] = (byte)((source[up + c] + source[up + right + c] + source[below + c] + source[below + right + c] + 2) >> 2);
                at += 4;
                up += right * 2;
                below += right * 2;
            }
        }
    }
}
