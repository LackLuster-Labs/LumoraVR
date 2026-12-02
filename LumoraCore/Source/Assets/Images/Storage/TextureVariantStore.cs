// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Buffers;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Threading;
using System.Threading.Tasks;
using K4os.Compression.LZ4;
using Lumora.Core.Logging;
using StbImageSharp;

namespace Lumora.Core.Assets;

// optional renderer acceleration, null = unsupported or not worth a GPU round trip
// source is immutable, a renderer may reuse its upload across the ladder
public interface ITextureVariantAccelerator
{
    Task<byte[][]?> BuildAsync(byte[] rgba, int sourceWidth, int sourceHeight, int width, int height,
        bool mipmaps, CancellationToken cancellationToken = default);
}

public sealed class TextureVariantData
{
    public byte[][] Levels { get; init; } = Array.Empty<byte[]>();

    public int Width { get; init; }
    public int Height { get; init; }
    public bool HasAlpha { get; init; }
    public TextureFormatKind ContentFormat { get; init; } = TextureFormatKind.Unknown;

    public byte[] BaseLevel => Levels.Length > 0 ? Levels[0] : Array.Empty<byte>();
    public int MipCount => System.Math.Max(1, Levels.Length);

    // counted, not estimated
    public long DecodedBytes
    {
        get
        {
            long total = 0;
            foreach (var level in Levels)
                total += level?.LongLength ?? 0;
            return total;
        }
    }
}

// variant URI = base URI + id like local://machine/hash~v1-max512-mips1-compnone so no manifest replicates
// LZ4 and raw payloads stay readable and are kept when smaller -xlinka
public static class TextureVariantStore
{
    public static ITextureVariantAccelerator? Accelerator { get; set; }

    // ladders built here for a peers picture in OwnLadders go on the workers background queue and never through the
    // renderers accelerator, so neither main nor the render thread pays for them
    internal static readonly System.Collections.Concurrent.ConcurrentDictionary<string, byte> BackgroundLadders = new(StringComparer.Ordinal);
    [ThreadStatic] private static bool t_cpuOnly;
    private const uint Magic = 0x5854564C; // "LVTX" little-endian
    // 2 keeps top-down rows, 3 adds filtered compression, both decode to the same pixels -xlinka
    private const ushort ContainerVersion = 3;
    private const ushort FlagLz4 = 1 << 0;
    private const ushort FlagFilteredBrotli = 1 << 1;

    public const string VariantExtension = ".lvtex";

    public const string MetadataExtension = ".lvmeta";

    public const string MetadataSuffix = "meta";

    // ADDRESSING

    public static string? GetVariantUri(string? baseUri, TextureVariantId id) =>
        id.IsOriginal ? baseUri : LocalDB.DeriveUri(baseUri, id.Identifier);

    public static string? GetMetadataUri(string? baseUri) => LocalDB.DeriveUri(baseUri, MetadataSuffix);

    // DECODE

    // rows stay top-down, renderer samples V=0 at row 0, mesh UVs are top-origin, UI has V=0 on the top edge
    // built-in decoder only reads PNG, JPEG, BMP, TGA, PSD, GIF. platform fallback set at startup, null = none -xlinka
    public delegate byte[]? PlatformImageDecoder(byte[] encoded, out int width, out int height);

    // animated sources the platform composites but cant hand over frame by frame like animated WebP, all frames on
    // one FrameSheet, cap as FrameSheet.Builder.Begin takes it
    public delegate FrameSheet? PlatformAnimatedDecoder(byte[] encoded, int cap);

    public static PlatformAnimatedDecoder? AnimatedDecoder { get; set; }

    public static PlatformImageDecoder? PlatformDecoder { get; set; }

    // optional lossless encoder, the upload path verifies its decoded pixels before using it -xlinka
    public static Func<byte[], int, int, byte[]?>? LosslessWebpEncoder { get; set; }

    // float sources never go through DecodeRgba, the 8-bit decoder silently fucking tone-maps Radiance
    // both kinds are read here on every platform, a broken file throws InvalidDataException with the reason -xlinka
    public static byte[]? DecodeRgbaHalf(byte[] encoded, out int width, out int height)
    {
        width = 0;
        height = 0;
        if (encoded == null || encoded.Length == 0)
            return null;
        if (ExrDecoder.IsExr(encoded))
            return ExrDecoder.DecodeHalf(encoded, out width, out height);
        if (RadianceRowDecoder.IsRadiance(encoded))
            return RadianceRowDecoder.DecodeHalf(encoded, out width, out height);
        return null;
    }

    public static byte[]? DecodeRgba(byte[] encoded, out int width, out int height)
    {
        width = 0;
        height = 0;
        if (encoded == null || encoded.Length == 0)
            return null;

        // neither the built-in decoder nor the platform reads bloody TIFF so no fall through, an unreadable TIFF
        // throws with the reason
        if (TiffDecoder.IsTiff(encoded))
            return TiffDecoder.Decode(encoded, out width, out height);

        // native only for PNGs both decoders read alike, max 8 bits a channel, sRGB gamma only, no colour profile
        // outside that native converts where the built-in keeps stored values -xlinka
        var native = PlatformDecoder;
        if (native != null && (IsJpeg(encoded) || IsPlainPng(encoded)))
        {
            var read = native(encoded, out width, out height);
            if (read != null && width > 0 && height > 0)
                return read;
        }

        try
        {
            using var stream = new MemoryStream(encoded);
            var result = ImageResult.FromStream(stream, ColorComponents.RedGreenBlueAlpha);
            if (result?.Data != null && result.Width > 0 && result.Height > 0)
            {
                width = result.Width;
                height = result.Height;
                return result.Data;
            }
        }
        catch (Exception) when (PlatformDecoder != null)
        {
            // fall through, an unreadable format is for the platform to handle not a failure
        }

        var platform = PlatformDecoder;
        if (platform == null)
            return null;

        var pixels = platform(encoded, out width, out height);
        return pixels != null && width > 0 && height > 0 ? pixels : null;
    }

    private static bool IsJpeg(byte[] data) => data.Length >= 4 && data[0] == 0xFF && data[1] == 0xD8 && data[2] == 0xFF;

    private static bool IsPlainPng(byte[] data)
    {
        if (data.Length < 33 || data[0] != 0x89 || data[1] != 0x50 || data[2] != 0x4E || data[3] != 0x47 || data[24] > 8)
            return false;
        long offset = 8;
        while (offset + 8 <= data.Length)
        {
            long length = (long)data[offset] << 24 | (long)data[offset + 1] << 16 | (long)data[offset + 2] << 8 | data[offset + 3];
            int a = data[offset + 4], b = data[offset + 5], c = data[offset + 6], e = data[offset + 7];
            // 45455 = stored form of 1/2.2, the gamma every sRGB image carries
            bool gamma = a == 'g' && b == 'A' && c == 'M' && e == 'A'
                && (offset + 12 > data.Length || (data[offset + 8] << 24 | data[offset + 9] << 16 | data[offset + 10] << 8 | data[offset + 11]) != 45455);
            bool primaries = a == 'c' && b == 'H' && c == 'R' && e == 'M';
            bool profile = a == 'i' && b == 'C' && c == 'C' && e == 'P';
            if (gamma || primaries || profile)
                return false;
            if (a == 'I' && b == 'D' && c == 'A' && e == 'T')
                return true;
            offset += 12 + length;
        }
        return false;
    }

    // RESAMPLING

    // box filter, each destination pixel averages the full source rect it covers so big reductions keep detail
    // alpha averaged straight not premultiplied, textures sample straight alpha and premultiplying here darkens cutout fringes
    public static byte[] Downscale(byte[] source, int srcWidth, int srcHeight, int dstWidth, int dstHeight)
    {
        if (dstWidth == srcWidth && dstHeight == srcHeight)
            return source;

        var dst = new byte[(long)dstWidth * dstHeight * 4];
        DownscaleInto(source, srcWidth, srcHeight, dst, dstWidth, dstHeight);
        return dst;
    }

    // same filter into a caller-owned buffer
    public static void DownscaleInto(ReadOnlySpan<byte> source, int srcWidth, int srcHeight, Span<byte> dst, int dstWidth, int dstHeight)
    {
        double xRatio = (double)srcWidth / dstWidth;
        double yRatio = (double)srcHeight / dstHeight;

        for (int y = 0; y < dstHeight; y++)
        {
            int y0 = (int)(y * yRatio);
            int y1 = System.Math.Max(y0 + 1, System.Math.Min(srcHeight, (int)System.Math.Ceiling((y + 1) * yRatio)));

            for (int x = 0; x < dstWidth; x++)
            {
                int x0 = (int)(x * xRatio);
                int x1 = System.Math.Max(x0 + 1, System.Math.Min(srcWidth, (int)System.Math.Ceiling((x + 1) * xRatio)));

                long r = 0, g = 0, b = 0, a = 0;
                int count = 0;
                for (int sy = y0; sy < y1; sy++)
                {
                    int row = sy * srcWidth * 4;
                    for (int sx = x0; sx < x1; sx++)
                    {
                        int o = row + sx * 4;
                        r += source[o];
                        g += source[o + 1];
                        b += source[o + 2];
                        a += source[o + 3];
                        count++;
                    }
                }

                if (count == 0)
                    count = 1;
                int d = (y * dstWidth + x) * 4;
                dst[d] = (byte)(r / count);
                dst[d + 1] = (byte)(g / count);
                dst[d + 2] = (byte)(b / count);
                dst[d + 3] = (byte)(a / count);
            }
        }
    }

    // each level filters from the one above, cheaper and smoother than resampling the base every time
    public static byte[][] BuildMipChain(byte[] baseLevel, int width, int height)
    {
        int levelCount = TextureMetadata.FullMipCount(width, height);
        var levels = new byte[levelCount][];
        levels[0] = baseLevel;

        int w = width, h = height;
        for (int level = 1; level < levelCount; level++)
        {
            int nw = System.Math.Max(1, w >> 1);
            int nh = System.Math.Max(1, h >> 1);
            levels[level] = Downscale(levels[level - 1], w, h, nw, nh);
            w = nw;
            h = nh;
        }

        return levels;
    }

    // CONTAINER

    public static byte[] Encode(TextureVariantData data)
    {
        long payloadLength = data.DecodedBytes;
        if (payloadLength > int.MaxValue)
            throw new InvalidOperationException($"Texture variant payload too large: {payloadLength} bytes");

        var payload = VariantWorkers.Scratch(0, (int)payloadLength);
        int offset = 0;
        foreach (var level in data.Levels)
        {
            if (level == null)
                continue;
            Buffer.BlockCopy(level, 0, payload, offset, level.Length);
            offset += level.Length;
        }
        return EncodePayload(payload.AsSpan(0, (int)payloadLength), data.Width, data.Height, data.ContentFormat, data.Levels.Length, data.HasAlpha);
    }

    private static byte[] EncodePayload(ReadOnlySpan<byte> payload, int width, int height, TextureFormatKind format, int levelCount, bool hasAlpha)
    {
        int bound = LZ4Codec.MaximumOutputSize(payload.Length);
        var scratch = VariantWorkers.Scratch(1, bound);
        int written = LZ4Codec.Encode(payload, scratch.AsSpan(0, bound), LZ4Level.L00_FAST);
        bool lz4 = written > 0 && written < payload.Length;
        ReadOnlySpan<byte> stored = lz4 ? scratch.AsSpan(0, written) : payload;
        ushort flags = lz4 ? FlagLz4 : (ushort)0;

        // the filtered rows and the packed copy of them go in worker buffers kept from rung to rung, a growing stream and a fresh
        // pack buffer were three rung sized arrays of garbage each - xlinka
        long rows = 0;
        for (int level = 0, rh = height; level < levelCount; level++, rh = System.Math.Max(1, rh >> 1))
            rows += rh;
        int filteredLength = checked(payload.Length + (int)rows);
        var filteredBuffer = VariantWorkers.Scratch(2, filteredLength);
        int filteredWritten;
        using (var filtered = new MemoryStream(filteredBuffer, 0, filteredLength, writable: true))
        {
            int offset = 0, w = width, h = height;
            for (int level = 0; level < levelCount; level++)
            {
                int size = checked(w * h * 4);
                TextureRowFilter.Write(filtered, payload.Slice(offset, size), w, h);
                offset += size;
                w = System.Math.Max(1, w >> 1);
                h = System.Math.Max(1, h >> 1);
            }
            filteredWritten = (int)filtered.Position;
        }
        var predicted = filteredBuffer.AsSpan(0, filteredWritten);
        int packedBound = BrotliEncoder.GetMaxCompressedLength(predicted.Length);
        var packed = VariantWorkers.Scratch(3, packedBound);
        if (BrotliEncoder.TryCompress(predicted, packed.AsSpan(0, packedBound), out int packedLength, quality: 5, window: 22)
            && packedLength < stored.Length)
        {
            stored = packed.AsSpan(0, packedLength);
            flags = FlagFilteredBrotli;
        }

        // written straight into a final-size blob, same layout as a little-endian BinaryWriter
        var blob = new byte[HeaderBytes + stored.Length];
        var header = blob.AsSpan();
        BinaryPrimitives.WriteUInt32LittleEndian(header, Magic);
        BinaryPrimitives.WriteUInt16LittleEndian(header.Slice(4), ContainerVersion);
        BinaryPrimitives.WriteUInt16LittleEndian(header.Slice(6), flags);
        BinaryPrimitives.WriteInt32LittleEndian(header.Slice(8), width);
        BinaryPrimitives.WriteInt32LittleEndian(header.Slice(12), height);
        header[16] = (byte)format;
        header[17] = (byte)System.Math.Min(byte.MaxValue, levelCount);
        header[18] = (byte)(hasAlpha ? 1 : 0);
        header[19] = 0; // reserved
        BinaryPrimitives.WriteInt32LittleEndian(header.Slice(20), payload.Length);
        BinaryPrimitives.WriteInt32LittleEndian(header.Slice(24), stored.Length);
        stored.CopyTo(blob.AsSpan(HeaderBytes));
        return blob;
    }

    private const int HeaderBytes = 28;

    // null on a truncated or foreign blob
    public static TextureVariantData? Decode(byte[]? blob)
    {
        if (blob == null || blob.Length < 24)
            return null;

        try
        {
            using var ms = new MemoryStream(blob, writable: false);
            using var r = new BinaryReader(ms);

            if (r.ReadUInt32() != Magic)
                return null;
            ushort version = r.ReadUInt16();
            if (version != 2 && version != ContainerVersion)
                return null;

            ushort flags = r.ReadUInt16();
            int width = r.ReadInt32();
            int height = r.ReadInt32();
            var format = (TextureFormatKind)r.ReadByte();
            int levelCount = r.ReadByte();
            bool hasAlpha = r.ReadByte() != 0;
            r.ReadByte(); // reserved
            int plainLength = r.ReadInt32();
            int storedLength = r.ReadInt32();

            if (width <= 0 || height <= 0 || width > 16384 || height > 16384
                || levelCount <= 0 || plainLength <= 0 || storedLength <= 0)
                return null;
            if (storedLength > ms.Length - ms.Position)
                return null;
            if ((flags & ~(FlagLz4 | FlagFilteredBrotli)) != 0
                || flags == (FlagLz4 | FlagFilteredBrotli) || (version == 2 && (flags & FlagFilteredBrotli) != 0)
                || levelCount > TextureMetadata.FullMipCount(width, height))
                return null;
            long expected = 0, rows = 0;
            int mw = width, mh = height;
            for (int level = 0; level < levelCount; level++)
            {
                expected += (long)mw * mh * 4;
                rows += mh;
                mw = System.Math.Max(1, mw >> 1);
                mh = System.Math.Max(1, mh >> 1);
            }
            if (expected != plainLength || expected + rows > 256 * 1024 * 1024)
                return null;

            // read in place, copying the stored bytes first costs one more rung-sized array. the levels are the only
            // arrays kept, unpacking goes through a rented buffer straight into them - xlinka
            int storedAt = (int)ms.Position;
            var levels = new byte[levelCount][];
            int w = width, h = height;
            for (int level = 0; level < levelCount; level++)
            {
                levels[level] = new byte[w * h * 4];
                w = System.Math.Max(1, w >> 1);
                h = System.Math.Max(1, h >> 1);
            }
            if ((flags & FlagFilteredBrotli) != 0)
            {
                int filteredLength = checked(plainLength + (int)rows);
                var filtered = ArrayPool<byte>.Shared.Rent(filteredLength);
                try
                {
                    if (!BrotliDecoder.TryDecompress(blob.AsSpan(storedAt, storedLength), filtered.AsSpan(0, filteredLength), out int decoded)
                        || decoded != filteredLength)
                        return null;
                    int from = 0;
                    mw = width;
                    mh = height;
                    for (int level = 0; level < levelCount; level++)
                    {
                        int filteredSize = levels[level].Length + mh;
                        if (!TextureRowFilter.Read(filtered.AsSpan(from, filteredSize), levels[level], mw, mh))
                            return null;
                        from += filteredSize;
                        mw = System.Math.Max(1, mw >> 1);
                        mh = System.Math.Max(1, mh >> 1);
                    }
                }
                finally
                {
                    ArrayPool<byte>.Shared.Return(filtered);
                }
            }
            else if ((flags & FlagLz4) != 0)
            {
                var plain = ArrayPool<byte>.Shared.Rent(plainLength);
                try
                {
                    if (LZ4Codec.Decode(blob.AsSpan(storedAt, storedLength), plain.AsSpan(0, plainLength)) != plainLength)
                        return null;
                    SplitLevels(plain, 0, levels);
                }
                finally
                {
                    ArrayPool<byte>.Shared.Return(plain);
                }
            }
            else
            {
                if (storedLength != plainLength)
                    return null;
                SplitLevels(blob, storedAt, levels);
            }

            return new TextureVariantData
            {
                Levels = levels,
                Width = width,
                Height = height,
                HasAlpha = hasAlpha,
                ContentFormat = format,
            };
        }
        catch (Exception ex)
        {
            Logger.Warn($"TextureVariantStore: malformed variant container ({ex.Message})");
            return null;
        }
    }

    // levels laid back to back from at, each filled whole - xlinka
    private static void SplitLevels(byte[] source, int at, byte[][] levels)
    {
        foreach (var level in levels)
        {
            Buffer.BlockCopy(source, at, level, 0, level.Length);
            at += level.Length;
        }
    }

    // GENERATION

    // base level area-downscaled to the variant size, mip chain built off that
    public static TextureVariantData BuildVariant(byte[] baseRgba, int srcWidth, int srcHeight, TextureVariantId id, bool hasAlpha, TextureFormatKind contentFormat)
    {
        var (width, height) = id.ResolveSize(srcWidth, srcHeight);
        byte[] level0 = (width == srcWidth && height == srcHeight)
            ? baseRgba
            : Downscale(baseRgba, srcWidth, srcHeight, width, height);

        var levels = id.Mipmaps ? BuildMipChain(level0, width, height) : new[] { level0 };

        return new TextureVariantData
        {
            Levels = levels,
            Width = width,
            Height = height,
            HasAlpha = hasAlpha,
            ContentFormat = contentFormat,
        };
    }

    // one rung, filtered and packed on the calling worker. accelerator levels when the renderer has one, else
    // BuildVariant's filter straight into the payload, same bytes either way
    private static byte[] BuildRung(byte[] rgba, int sourceWidth, int sourceHeight, TextureVariantId id, bool hasAlpha, TextureFormatKind format,
        CancellationToken ct, out int width, out int height, out int levelCount, out long decodedBytes)
    {
        (width, height) = id.ResolveSize(sourceWidth, sourceHeight);
        levelCount = id.Mipmaps ? TextureMetadata.FullMipCount(width, height) : 1;
        if (!t_cpuOnly && Accelerator is { } accelerator)
        {
            try
            {
                var levels = accelerator.BuildAsync(rgba, sourceWidth, sourceHeight, width, height, id.Mipmaps, ct).GetAwaiter().GetResult();
                ct.ThrowIfCancellationRequested();
                bool valid = levels?.Length == levelCount;
                long total = 0;
                int w = width, h = height;
                for (int i = 0; valid && i < levelCount; i++)
                {
                    valid = levels![i]?.LongLength == (long)w * h * 4;
                    total += (long)w * h * 4;
                    w = System.Math.Max(1, w >> 1);
                    h = System.Math.Max(1, h >> 1);
                }
                if (valid)
                {
                    decodedBytes = total;
                    var payload = VariantWorkers.Scratch(0, (int)total);
                    int at = 0;
                    foreach (var level in levels!)
                    {
                        Buffer.BlockCopy(level, 0, payload, at, level.Length);
                        at += level.Length;
                    }
                    return EncodePayload(payload.AsSpan(0, at), width, height, format, levelCount, hasAlpha);
                }
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
            catch (Exception ex)
            {
                Logger.Warn($"TextureVariantStore: accelerator unavailable, using CPU ({ex.Message})");
            }
        }

        // level 0 from the source, each next level from the one before, back to back in the payload like the
        // container layout, no per-level arrays
        bool same = width == sourceWidth && height == sourceHeight;
        int size = same ? rgba.Length : width * height * 4;
        long length = size;
        int lw = width, lh = height;
        for (int level = 1; level < levelCount; level++)
        {
            lw = System.Math.Max(1, lw >> 1);
            lh = System.Math.Max(1, lh >> 1);
            length += (long)lw * lh * 4;
        }
        if (length > int.MaxValue)
            throw new InvalidOperationException($"Texture variant payload too large: {length} bytes");
        decodedBytes = length;
        var chain = VariantWorkers.Scratch(0, (int)length);
        if (same)
            Buffer.BlockCopy(rgba, 0, chain, 0, size);
        else
            DownscaleInto(rgba, sourceWidth, sourceHeight, chain.AsSpan(0, size), width, height);
        int offset = 0, cw = width, ch = height;
        for (int level = 1; level < levelCount; level++)
        {
            ct.ThrowIfCancellationRequested();
            int nw = System.Math.Max(1, cw >> 1);
            int nh = System.Math.Max(1, ch >> 1);
            int next = nw * nh * 4;
            DownscaleInto(chain.AsSpan(offset, cw * ch * 4), cw, ch, chain.AsSpan(offset + size, next), nw, nh);
            offset += size;
            size = next;
            cw = nw;
            ch = nh;
        }
        return EncodePayload(chain.AsSpan(0, (int)length), width, height, format, levelCount, hasAlpha);
    }

    public static Task<TextureMetadata?> GenerateAsync(
        LocalDB db,
        string baseLocalUri,
        bool isNormalMap = false,
        bool mipmaps = true,
        TextureCompressionKind compression = TextureCompressionKind.Block,
        CancellationToken ct = default)
    {
        if (db == null || string.IsNullOrEmpty(baseLocalUri))
            return Task.FromResult<TextureMetadata?>(null);
        return OneAtATimeAsync(baseLocalUri, () => GenerateNowAsync(db, baseLocalUri, isNormalMap, mipmaps, compression, ct), ct);
    }

    // no decode when all rungs exist. normal-map mark passes through so a save doesn't reset what the import set -xlinka
    public static Task<TextureMetadata?> EnsureLadderAsync(LocalDB db, string baseLocalUri, CancellationToken ct = default)
    {
        if (db == null || string.IsNullOrEmpty(baseLocalUri))
            return Task.FromResult<TextureMetadata?>(null);
        return OneAtATimeAsync(baseLocalUri, async () =>
        {
            var known = await TryLoadMetadataAsync(db, baseLocalUri).ConfigureAwait(false);
            if (known != null && known.Width > 0 && HasLadder(db, baseLocalUri, known))
                return known;
            return await GenerateNowAsync(db, baseLocalUri, known?.IsNormalMap ?? false, ct: ct).ConfigureAwait(false) ?? known;
        }, ct);
    }

    // rungs a save uploads, the full-chain ladder under the block-compressible address every load reads, none for HDR
    public static List<TextureVariantId> UploadPlan(TextureMetadata metadata)
    {
        if (metadata.IsHdr || metadata.IsAnimated || metadata.Width <= 0)
            return new List<TextureVariantId>();
        var plan = TextureVariantId.PlanFor(metadata.Width, metadata.Height, true, TextureCompressionKind.Block);
        int cap = EngineSettings.MaxTextureSize;
        if (cap > 0)
            plan.RemoveAll(id => id.MaxSize > cap);
        return plan;
    }

    private static bool HasLadder(LocalDB db, string baseLocalUri, TextureMetadata metadata)
    {
        var sidecar = GetMetadataUri(baseLocalUri);
        if (sidecar == null || !db.Exists(sidecar))
            return false;
        foreach (var id in UploadPlan(metadata))
        {
            var uri = GetVariantUri(baseLocalUri, id);
            if (uri == null || !db.Exists(uri))
                return false;
        }
        return true;
    }

    // one generation per texture at a time. import, first-load background fill and save upload can all hit the same
    // texture at once
    // two writers on one derived file fail on bloody Windows or hand a reader half a rung. keyed by record not by the
    // machine in the address -xlinka
    private static readonly Dictionary<string, (SemaphoreSlim Gate, int Users)> _turns = new(StringComparer.Ordinal);

    private static async Task<T> OneAtATimeAsync<T>(string baseLocalUri, Func<Task<T>> work, CancellationToken ct = default)
    {
        string key = baseLocalUri.Substring(baseLocalUri.LastIndexOf('/') + 1);
        SemaphoreSlim gate;
        lock (_turns)
        {
            _turns.TryGetValue(key, out var turn);
            gate = turn.Gate ?? new SemaphoreSlim(1, 1);
            _turns[key] = (gate, turn.Users + 1);
        }
        try
        {
            await gate.WaitAsync(ct).ConfigureAwait(false);
            try
            {
                return await work().ConfigureAwait(false);
            }
            finally
            {
                gate.Release();
            }
        }
        finally
        {
            lock (_turns)
            {
                var turn = _turns[key];
                if (turn.Users <= 1)
                    _turns.Remove(key);
                else
                    _turns[key] = (turn.Gate, turn.Users - 1);
            }
        }
    }

    // GENERATION WORKERS. -xlinka
    private static async Task<TextureMetadata?> GenerateNowAsync(
        LocalDB db,
        string baseLocalUri,
        bool isNormalMap = false,
        bool mipmaps = true,
        TextureCompressionKind compression = TextureCompressionKind.Block,
        CancellationToken ct = default)
    {
        if (db == null || string.IsNullOrEmpty(baseLocalUri))
            return null;

        try
        {
            return await VariantWorkers.Run("ladder of " + baseLocalUri, token =>
            {
                t_cpuOnly = BackgroundLadders.ContainsKey(baseLocalUri);
                try
                {
                    return GenerateOnWorker(db, baseLocalUri, isNormalMap, mipmaps, compression, token);
                }
                finally
                {
                    t_cpuOnly = false;
                }
            }, urgent: false, ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            // workers stopped because the engine is shutting down, the next run can make whatevers missing
            return null;
        }
    }

    private static TextureMetadata? GenerateOnWorker(
        LocalDB db,
        string baseLocalUri,
        bool isNormalMap,
        bool mipmaps,
        TextureCompressionKind compression,
        CancellationToken ct)
    {
        bool changed = false;
        try
        {
            var sourceBytes = db.ReadAssetBytesAsync(baseLocalUri).GetAwaiter().GetResult();
            if (sourceBytes == null || sourceBytes.Length == 0)
            {
                Logger.Warn($"TextureVariantStore: no source bytes for '{baseLocalUri}'");
                return null;
            }
            ct.ThrowIfCancellationRequested();

            byte[]? rgba;
            int width, height, sourceWidth, sourceHeight;
            // works from the source as this machine holds it, under a size cap the base decodes already reduced and
            // rungs above the cap arent made here
            // the sidecar still names the sources real size
            int cap = EngineSettings.MaxTextureSize;

            // HDR source only gets its sidecar so joiners learn size and HDR without pulling pixels
            // rungs are RGBA8 and an RGBA8 rung of a radiance map is just clipped shite
            if (TextureMetadata.DetectHdr(sourceBytes))
            {
                // the texture's own load files the same sidecar from the decode it already did
                var filed = TextureMetadata.ReadFrom(db.GetAssetMetadata(baseLocalUri));
                var filedSidecar = GetMetadataUri(baseLocalUri);
                if (filed is { IsHdr: true, Width: > 0 } && filedSidecar != null && db.Exists(filedSidecar))
                    return filed;
                byte[]? half;
                try
                {
                    half = CappedImageDecoder.DecodeRgbaHalf(sourceBytes, cap, out width, out height, out sourceWidth, out sourceHeight);
                }
                catch (InvalidDataException)
                {
                    // the texture's load reports why, once
                    return null;
                }
                catch (Exception ex)
                {
                    Logger.Warn($"TextureVariantStore: cannot decode HDR '{baseLocalUri}': {ex.Message}");
                    return null;
                }
                if (half == null || width <= 0 || height <= 0)
                    return null;

                int hdrMips = mipmaps ? TextureMetadata.FullMipCount(sourceWidth, sourceHeight) : 1;
                var hdrMeta = AsSource(TextureMetadata.AnalyzeHalf(half, width, height, hdrMips,
                    sourceBytes.LongLength,
                    TextureMetadata.ComputeGpuBytes(TextureFormatKind.RGBA16F, sourceWidth, sourceHeight, hdrMips),
                    isNormalMap), sourceWidth, sourceHeight);
                ct.ThrowIfCancellationRequested();
                changed = true;
                db.SetAssetMetadataAsync(baseLocalUri, bag => hdrMeta.WriteTo(bag), writeIndex: false).GetAwaiter().GetResult();
                var hdrSidecar = GetMetadataUri(baseLocalUri);
                if (hdrSidecar != null && !db.Exists(hdrSidecar))
                {
                    db.SaveDerivedAssetAsync(baseLocalUri, MetadataSuffix, hdrMeta.ToSidecarBytes(), MetadataExtension, writeIndex: false)
                        .GetAwaiter().GetResult();
                }
                return hdrMeta;
            }

            try
            {
                rgba = CappedImageDecoder.DecodeRgba(sourceBytes, cap, out width, out height, out sourceWidth, out sourceHeight);
            }
            catch (Exception ex)
            {
                Logger.Warn($"TextureVariantStore: cannot decode '{baseLocalUri}': {ex.Message}");
                return null;
            }

            if (rgba == null || width <= 0 || height <= 0)
                return null;
            ct.ThrowIfCancellationRequested();

            // animated source gets a sidecar marking it animated and no rungs, a rung would be its first frame and
            // the load a permanent still. overwrites an older sidecar, which a GIF imported before frame counting
            // carries -xlinka
            int frames = SourceFrames(sourceBytes);
            if (frames > 1)
            {
                var animated = AsSource(TextureMetadata.Analyze(
                    rgba, width, height, 1,
                    sourceBytes.LongLength, (long)sourceWidth * sourceHeight * 4,
                    TextureMetadata.DetectSRgb(sourceBytes), isNormalMap), sourceWidth, sourceHeight).WithFrames(frames);
                changed = true;
                db.SetAssetMetadataAsync(baseLocalUri, bag => animated.WriteTo(bag), writeIndex: false).GetAwaiter().GetResult();
                db.SaveDerivedAssetAsync(baseLocalUri, MetadataSuffix, animated.ToSidecarBytes(), MetadataExtension, writeIndex: false)
                    .GetAwaiter().GetResult();
                return animated;
            }

            // base metadata describes the SOURCE as uploaded, source resolution, renderer mip count, measured channel usage
            int baseMips = mipmaps ? TextureMetadata.FullMipCount(sourceWidth, sourceHeight) : 1;
            long baseDecoded = mipmaps
                ? TextureMetadata.ComputeGpuBytes(TextureFormatKind.RGBA8, sourceWidth, sourceHeight, baseMips)
                : (long)sourceWidth * sourceHeight * 4;

            var metadata = AsSource(TextureMetadata.Analyze(
                rgba, width, height, baseMips,
                sourceBytes.LongLength, baseDecoded,
                TextureMetadata.DetectSRgb(sourceBytes), isNormalMap), sourceWidth, sourceHeight);

            changed = true;
            db.SetAssetMetadataAsync(baseLocalUri, bag => metadata.WriteTo(bag), writeIndex: false).GetAwaiter().GetResult();

            var sidecarUri = GetMetadataUri(baseLocalUri);
            if (sidecarUri != null && !db.Exists(sidecarUri))
            {
                db.SaveDerivedAssetAsync(baseLocalUri, MetadataSuffix, metadata.ToSidecarBytes(), MetadataExtension, writeIndex: false)
                    .GetAwaiter().GetResult();
            }

            var plan = TextureVariantId.PlanFor(sourceWidth, sourceHeight, mipmaps, compression);
            int heldEdge = System.Math.Max(width, height);
            foreach (var id in plan)
            {
                var uri = GetVariantUri(baseLocalUri, id);
                if (uri == null || db.Exists(uri) || id.MaxSize > heldEdge)
                    continue;
                ct.ThrowIfCancellationRequested();

                var blob = BuildRung(rgba, width, height, id, metadata.HasAlpha, metadata.ContentFormat, ct,
                    out int rungWidth, out int rungHeight, out int rungLevels, out long rungDecoded);
                ct.ThrowIfCancellationRequested();
                if (db.SaveDerivedAssetAsync(baseLocalUri, id.Identifier, blob, VariantExtension, writeIndex: false).GetAwaiter().GetResult() == null)
                    continue;

                var variantMeta = new TextureMetadata
                {
                    Width = rungWidth,
                    Height = rungHeight,
                    ContentFormat = metadata.ContentFormat,
                    HasAlpha = metadata.HasAlpha,
                    MipCount = System.Math.Max(1, rungLevels),
                    SourceBytes = blob.LongLength,
                    DecodedBytes = rungDecoded,
                    SRgb = metadata.SRgb,
                    IsNormalMap = isNormalMap,
                    VariantId = id.Identifier,
                };
                db.SetAssetMetadataAsync(uri, bag => variantMeta.WriteTo(bag), writeIndex: false).GetAwaiter().GetResult();

                Logger.Debug($"TextureVariantStore: {baseLocalUri} -> {id.Identifier} " +
                           $"({rungWidth}x{rungHeight}, {rungLevels} mips, {blob.Length / 1024} KB on disk)");
            }

            return metadata;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            Logger.Error($"TextureVariantStore: variant generation failed for '{baseLocalUri}': {ex.Message}");
            return null;
        }
        finally
        {
            if (changed)
                _ = db.SaveRecordsAsync();
        }
    }

    public static async Task RecordAnalysisAsync(LocalDB db, string baseLocalUri, TextureMetadata analyzed, int sourceWidth, int sourceHeight)
    {
        try
        {
            await OneAtATimeAsync(baseLocalUri, async () =>
            {
                var metadata = AsSource(analyzed, sourceWidth, sourceHeight);
                bool changed = false;
                // records from before frame counting get replaced, only GIF/WebP get re-read for it
                var known = TextureMetadata.ReadFrom(db.GetAssetMetadata(baseLocalUri));
                bool stale = known is { Frames: 0 } && metadata.Frames > 0;
                if (known is not { Width: > 0 } || stale)
                {
                    await db.SetAssetMetadataAsync(baseLocalUri, bag => metadata.WriteTo(bag), writeIndex: false).ConfigureAwait(false);
                    changed = true;
                }
                var sidecarUri = GetMetadataUri(baseLocalUri);
                if (sidecarUri != null && (stale || !db.Exists(sidecarUri)))
                {
                    await db.SaveDerivedAssetAsync(baseLocalUri, MetadataSuffix, metadata.ToSidecarBytes(), MetadataExtension, writeIndex: false)
                        .ConfigureAwait(false);
                    changed = true;
                }
                if (changed)
                    await db.SaveRecordsAsync().ConfigureAwait(false);
                return true;
            }).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            Logger.Warn($"TextureVariantStore: could not record the analysis of '{baseLocalUri}': {ex.Message}");
        }
    }

    private static TextureMetadata AsSource(TextureMetadata analyzed, int sourceWidth, int sourceHeight)
    {
        if (analyzed.Width == sourceWidth && analyzed.Height == sourceHeight)
            return analyzed;
        return new TextureMetadata
        {
            Width = sourceWidth,
            Height = sourceHeight,
            ContentFormat = analyzed.ContentFormat,
            HasAlpha = analyzed.HasAlpha,
            MipCount = analyzed.MipCount,
            SourceBytes = analyzed.SourceBytes,
            DecodedBytes = analyzed.DecodedBytes,
            SRgb = analyzed.SRgb,
            IsNormalMap = analyzed.IsNormalMap,
            IsHdr = analyzed.IsHdr,
            VariantId = analyzed.VariantId,
            Frames = analyzed.Frames,
        };
    }

    // frame count, >1 only for animated GIF or WebP
    public static int SourceFrames(ReadOnlySpan<byte> encoded)
    {
        int frames = GifDecoder.IsGif(encoded) ? GifDecoder.CountFrames(encoded) : WebpStill.CountFrames(encoded);
        return System.Math.Max(1, frames);
    }

    // pre-frame-count record on a format that can animate, its ladder might be just the first frame so load the file
    // and record the count
    public static bool MayBeAnimated(LocalDB db, string baseLocalUri, TextureMetadata metadata)
    {
        if (metadata.Frames != 0)
            return false;
        var extension = db.GetExtension(baseLocalUri);
        return string.Equals(extension, ".gif", StringComparison.OrdinalIgnoreCase)
            || string.Equals(extension, ".webp", StringComparison.OrdinalIgnoreCase);
    }

    // read straight off the URI, same as the peer transferer resolves an owner
    public static bool IsOwnedLocally(LocalDB db, string? localUri)
    {
        if (db == null || string.IsNullOrEmpty(localUri) || !localUri!.StartsWith("local://", StringComparison.Ordinal))
            return true;
        int slash = localUri.IndexOf('/', 8);
        var machineId = slash > 8 ? localUri.Substring(8, slash - 8) : localUri.Substring(8);
        return string.Equals(machineId, db.MachineId, StringComparison.Ordinal);
    }

    public static async Task<TextureMetadata?> TryLoadMetadataAsync(LocalDB? db, string? baseLocalUri, AssetManager? manager = null)
    {
        if (db == null || string.IsNullOrEmpty(baseLocalUri))
            return null;

        var fromRecord = TextureMetadata.ReadFrom(db.GetAssetMetadata(baseLocalUri!));
        if (fromRecord != null)
            return fromRecord;

        var sidecarUri = GetMetadataUri(baseLocalUri);
        if (sidecarUri == null)
            return null;

        if (db.Exists(sidecarUri))
        {
            var local = await db.ReadAssetBytesAsync(sidecarUri).ConfigureAwait(false);
            return TextureMetadata.FromSidecarBytes(local);
        }

        if (manager == null
            || IsOwnedLocally(db, baseLocalUri)
            || Networking.Session.SessionAssetTransferer.ForLocalAsset(baseLocalUri!) == null)
            return null;

        byte[]? bytes;
        try
        {
            using var ask = Nexus.Cloud.Cdn.ContentAsk.Use(Nexus.Cloud.Cdn.ContentUrgency.Lookup, null, 256);
            bytes = await manager.RequestGather(new Uri(sidecarUri)).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            Logger.Warn($"TextureVariantStore: metadata fetch failed for {sidecarUri}: {ex.Message}");
            return null;
        }

        var metadata = TextureMetadata.FromSidecarBytes(bytes);
        if (metadata != null && bytes != null)
            await db.SaveDerivedAssetAsync(baseLocalUri!, MetadataSuffix, bytes, MetadataExtension, received: true).ConfigureAwait(false);
        return metadata;
    }

    // generation already running, so a texture on twenty slots queues one pass, not twenty
    private static readonly HashSet<string> _generating = new(StringComparer.Ordinal);

    private const int LadderPatienceMs = 30000;

    // owned assets only, a peers texture is the peers to generate and requests get the original till then
    // ct is the callers, cancelled on texture unload which drops queued ladders. next load queues again -xlinka
    public static void EnsureGeneratedInBackground(LocalDB? db, string? baseLocalUri, bool isNormalMap = false, bool mipmaps = true,
        CancellationToken ct = default)
    {
        if (db == null || string.IsNullOrEmpty(baseLocalUri) || !IsOwnedLocally(db, baseLocalUri) || ct.IsCancellationRequested)
            return;

        lock (_generating)
        {
            if (!_generating.Add(baseLocalUri!))
                return;
        }

        _ = Task.Run(async () =>
        {
            try
            {
                await Task.WhenAny(TextureAsset.LoadsIdle, Task.Delay(LadderPatienceMs, ct)).ConfigureAwait(false);
                ct.ThrowIfCancellationRequested();
                await GenerateAsync(db, baseLocalUri!, isNormalMap, mipmaps, ct: ct).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
            }
            catch (Exception ex)
            {
                Logger.Warn($"TextureVariantStore: background generation failed for '{baseLocalUri}': {ex.Message}");
            }
            finally
            {
                lock (_generating)
                    _generating.Remove(baseLocalUri!);
            }
        });
    }

    public static List<TextureVariantId> ListCachedVariants(LocalDB? db, string? baseLocalUri)
    {
        var found = new List<TextureVariantId>();
        if (db == null || string.IsNullOrEmpty(baseLocalUri))
            return found;

        foreach (int bucket in TextureVariantId.SizeBuckets)
        {
            foreach (bool mips in new[] { true, false })
            {
                foreach (var compression in new[] { TextureCompressionKind.Block, TextureCompressionKind.None })
                {
                    var id = new TextureVariantId(bucket, mips, compression);
                    var uri = GetVariantUri(baseLocalUri, id);
                    if (uri != null && db.Exists(uri))
                        found.Add(id);
                }
            }
        }
        return found;
    }
}
