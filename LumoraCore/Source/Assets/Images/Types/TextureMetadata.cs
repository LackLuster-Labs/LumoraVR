// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Globalization;

namespace Lumora.Core.Assets;

// uncompressed entries = channels the content actually USES, scanned from decoded pixels
// BC entries = a block compressed GPU resource
public enum TextureFormatKind
{
    Unknown = 0,
    R8,
    RG8,
    RGB8,
    RGBA8,
    BC1_RGB,
    BC3_RGBA,
    BC4_R,
    BC5_RG,
    BC7_RGBA,
    // appended after the sidecar shipped. the name is persisted, order above here is frozen
    // RGBA16F = uncompressed HDR, BC6H = our only HDR block format, ETC2/ASTC = what a headset holds -xlinka
    RGBA16F,
    BC6H_RGB,
    ETC2_RGB8,
    ETC2_RGBA8,
    ASTC_4x4,
}

public static class TextureFormatKindExtensions
{
    // 4x4 blocks.
    public static bool IsBlockCompressed(this TextureFormatKind format) => format switch
    {
        TextureFormatKind.BC1_RGB or TextureFormatKind.BC3_RGBA or TextureFormatKind.BC4_R
            or TextureFormatKind.BC5_RG or TextureFormatKind.BC7_RGBA or TextureFormatKind.BC6H_RGB
            or TextureFormatKind.ETC2_RGB8 or TextureFormatKind.ETC2_RGBA8 or TextureFormatKind.ASTC_4x4 => true,
        _ => false,
    };

    // 0 when not block compressed
    public static int BlockBytes(this TextureFormatKind format) => format switch
    {
        TextureFormatKind.BC1_RGB or TextureFormatKind.BC4_R or TextureFormatKind.ETC2_RGB8 => 8,
        TextureFormatKind.BC3_RGBA or TextureFormatKind.BC5_RG or TextureFormatKind.BC7_RGBA
            or TextureFormatKind.BC6H_RGB or TextureFormatKind.ETC2_RGBA8 or TextureFormatKind.ASTC_4x4 => 16,
        _ => 0,
    };

    // 0 when block compressed or unknown
    public static int BytesPerPixel(this TextureFormatKind format) => format switch
    {
        TextureFormatKind.R8 => 1,
        TextureFormatKind.RG8 => 2,
        TextureFormatKind.RGB8 => 3,
        TextureFormatKind.RGBA8 => 4,
        TextureFormatKind.RGBA16F => 8,
        _ => 0,
    };

    public static bool HasAlphaChannel(this TextureFormatKind format) => format switch
    {
        TextureFormatKind.RGBA8 or TextureFormatKind.BC3_RGBA or TextureFormatKind.BC7_RGBA
            or TextureFormatKind.RGBA16F or TextureFormatKind.ETC2_RGBA8 or TextureFormatKind.ASTC_4x4 => true,
        _ => false,
    };

    // values past 1.0 survive here, every other kind clips to 0..1
    public static bool IsHdr(this TextureFormatKind format) =>
        format is TextureFormatKind.RGBA16F or TextureFormatKind.BC6H_RGB;

    public static string Label(this TextureFormatKind format) => format switch
    {
        TextureFormatKind.BC1_RGB => "BC1",
        TextureFormatKind.BC3_RGBA => "BC3",
        TextureFormatKind.BC4_R => "BC4",
        TextureFormatKind.BC5_RG => "BC5",
        TextureFormatKind.BC7_RGBA => "BC7",
        TextureFormatKind.BC6H_RGB => "BC6H",
        TextureFormatKind.ETC2_RGB8 => "ETC2 RGB",
        TextureFormatKind.ETC2_RGBA8 => "ETC2 RGBA",
        TextureFormatKind.ASTC_4x4 => "ASTC 4x4",
        TextureFormatKind.RGBA16F => "RGBA16F",
        TextureFormatKind.Unknown => "unknown",
        _ => format.ToString(),
    };
}

public sealed class TextureMetadata
{
    public int Width { get; init; }

    public int Height { get; init; }

    public TextureFormatKind ContentFormat { get; init; } = TextureFormatKind.Unknown;

    // null until the renderer reports it, never assumed
    public TextureFormatKind? GpuFormat { get; set; }

    // scanned, never assumed
    public bool HasAlpha { get; init; }

    // 1 = base level only
    public int MipCount { get; init; } = 1;

    public long SourceBytes { get; init; }

    // mips included
    public long DecodedBytes { get; init; }

    // not inferred from usage
    public bool? SRgb { get; init; }

    // never guessed from file name or pixel stats
    public bool IsNormalMap { get; init; }

    // float source = Radiance or EXR, RGBA half pixels, no resolution ladder, never pick a format that clips to 0..1
    // set from the file signature never pixel stats -xlinka
    public bool IsHdr { get; init; }

    // null for the base asset
    public string? VariantId { get; init; }

    // frames in the source, 1 still, more animated, 0 if the record predates the count
    // animated sources have no ladder cos every rung is a still, they always load from their own file into a
    // FrameSheet, Width/Height = frame size -xlinka
    public int Frames { get; init; } = 1;

    public bool IsAnimated => Frames > 1;

    public TextureMetadata WithFrames(int frames) => new()
    {
        Width = Width,
        Height = Height,
        ContentFormat = ContentFormat,
        GpuFormat = GpuFormat,
        HasAlpha = HasAlpha,
        MipCount = MipCount,
        SourceBytes = SourceBytes,
        DecodedBytes = DecodedBytes,
        SRgb = SRgb,
        IsNormalMap = IsNormalMap,
        IsHdr = IsHdr,
        VariantId = VariantId,
        Frames = frames,
    };

    // from the reported GPU format and real size/mips, null while GpuFormat is unknown
    public long? GpuBytes =>
        GpuFormat is { } format ? ComputeGpuBytes(format, Width, Height, MipCount) : null;

    // null while the full mip chain is resident and otherwise the renderer reports retained bytes - xlinka
    private long _cardBytes = -1;

    public long? CardBytes
    {
        get
        {
            long bytes = System.Threading.Volatile.Read(ref _cardBytes);
            return bytes < 0 ? null : bytes;
        }
        set => System.Threading.Volatile.Write(ref _cardBytes, value is { } bytes && bytes >= 0 ? bytes : -1);
    }

    // block formats round each level up to whole 4x4 blocks, that's what the driver allocates
    public static long ComputeGpuBytes(TextureFormatKind format, int width, int height, int mipCount)
    {
        if (width <= 0 || height <= 0 || mipCount <= 0)
            return 0;

        long total = 0;
        int w = width, h = height;
        for (int level = 0; level < mipCount; level++)
        {
            total += LevelBytes(format, w, h);
            if (w == 1 && h == 1)
                break;
            w = System.Math.Max(1, w >> 1);
            h = System.Math.Max(1, h >> 1);
        }
        return total;
    }

    public static long LevelBytes(TextureFormatKind format, int width, int height)
    {
        if (width <= 0 || height <= 0)
            return 0;

        if (format.IsBlockCompressed())
        {
            long blocksX = (width + 3) / 4;
            long blocksY = (height + 3) / 4;
            return blocksX * blocksY * format.BlockBytes();
        }

        int bpp = format.BytesPerPixel();
        return bpp <= 0 ? 0 : (long)width * height * bpp;
    }

    public static int FullMipCount(int width, int height)
    {
        int levels = 1;
        int w = System.Math.Max(1, width), h = System.Math.Max(1, height);
        while (w > 1 || h > 1)
        {
            w = System.Math.Max(1, w >> 1);
            h = System.Math.Max(1, h >> 1);
            levels++;
        }
        return levels;
    }

    public static TextureMetadata Analyze(
        byte[] rgba,
        int width,
        int height,
        int mipCount,
        long sourceBytes,
        long decodedBytes,
        bool? srgb,
        bool isNormalMap,
        string? variantId = null)
    {
        bool hasAlpha = false;
        bool grayscale = true;
        bool blueUnused = true;

        int pixels = width * height;
        if (rgba != null && pixels > 0 && rgba.Length >= pixels * 4)
        {
            for (int i = 0, o = 0; i < pixels; i++, o += 4)
            {
                byte r = rgba[o], g = rgba[o + 1], b = rgba[o + 2], a = rgba[o + 3];
                if (a != 255)
                    hasAlpha = true;
                if (grayscale && (r != g || g != b))
                    grayscale = false;
                if (blueUnused && b != 0)
                    blueUnused = false;
                if (hasAlpha && !grayscale && !blueUnused)
                    break;
            }
        }
        else
        {
            // nothing to scan, report the layout we hold and claim no channel facts
            grayscale = false;
            blueUnused = false;
        }

        TextureFormatKind content;
        if (hasAlpha)
            content = TextureFormatKind.RGBA8;
        else if (grayscale)
            content = TextureFormatKind.R8;
        else if (blueUnused)
            content = TextureFormatKind.RG8;
        else
            content = TextureFormatKind.RGB8;

        return new TextureMetadata
        {
            Width = width,
            Height = height,
            ContentFormat = content,
            HasAlpha = hasAlpha,
            MipCount = System.Math.Max(1, mipCount),
            SourceBytes = sourceBytes,
            DecodedBytes = decodedBytes,
            SRgb = srgb,
            IsNormalMap = isNormalMap,
            VariantId = variantId,
        };
    }

    // half float Analyze. only alpha is scanned, grayscale/unused-blue mean nothing for radiance and nothing picks a
    // narrower HDR layout
    // alpha = any texel whose alpha half isnt exactly 1.0, 0x3C00 -xlinka
    public static TextureMetadata AnalyzeHalf(
        byte[] rgbaHalf,
        int width,
        int height,
        int mipCount,
        long sourceBytes,
        long decodedBytes,
        bool isNormalMap,
        string? variantId = null)
    {
        bool hasAlpha = false;
        int pixels = width * height;
        if (rgbaHalf != null && pixels > 0 && rgbaHalf.LongLength >= (long)pixels * 8)
        {
            for (int i = 0, o = 6; i < pixels; i++, o += 8)
            {
                if (rgbaHalf[o] != 0x00 || rgbaHalf[o + 1] != 0x3C)
                {
                    hasAlpha = true;
                    break;
                }
            }
        }

        return new TextureMetadata
        {
            Width = width,
            Height = height,
            ContentFormat = TextureFormatKind.RGBA16F,
            HasAlpha = hasAlpha,
            MipCount = System.Math.Max(1, mipCount),
            SourceBytes = sourceBytes,
            DecodedBytes = decodedBytes,
            SRgb = false,
            IsNormalMap = isNormalMap,
            IsHdr = true,
            VariantId = variantId,
        };
    }

    // Radiance starts "#?RADIANCE" or "#?RGBE", OpenEXR with magic 76 2F 31 01
    // both are float, an 8-bit decode silently tone-maps them, so this runs BEFORE any decoder sees the bytes -xlinka
    public static bool DetectHdr(byte[]? encoded)
    {
        if (encoded == null || encoded.Length < 4)
            return false;
        if (encoded[0] == 0x76 && encoded[1] == 0x2F && encoded[2] == 0x31 && encoded[3] == 0x01)
            return true;
        return encoded[0] == (byte)'#' && encoded[1] == (byte)'?';
    }

    public static bool? DetectSRgb(byte[] encoded)
    {
        if (encoded == null || encoded.Length < 16)
            return null;

        // PNG = 8 byte signature then length-prefixed chunks
        if (encoded[0] == 0x89 && encoded[1] == 0x50 && encoded[2] == 0x4E && encoded[3] == 0x47)
        {
            int offset = 8;
            while (offset + 8 <= encoded.Length)
            {
                long length = ((long)encoded[offset] << 24) | ((long)encoded[offset + 1] << 16)
                    | ((long)encoded[offset + 2] << 8) | encoded[offset + 3];
                if (length < 0 || length > int.MaxValue - 12)
                    return null;

                string type = string.Concat(
                    (char)encoded[offset + 4], (char)encoded[offset + 5],
                    (char)encoded[offset + 6], (char)encoded[offset + 7]);

                switch (type)
                {
                    case "sRGB":
                    case "iCCP":
                        return true;
                    case "gAMA":
                        if (offset + 12 <= encoded.Length)
                        {
                            long gamma = ((long)encoded[offset + 8] << 24) | ((long)encoded[offset + 9] << 16)
                                | ((long)encoded[offset + 10] << 8) | encoded[offset + 11];
                            // 45455 = 1/2.2 in PNG's 1/100000 fixed point, anything near it is sRGB-ish
                            return System.Math.Abs(gamma - 45455) < 1000;
                        }
                        return null;
                    case "IDAT":
                    case "IEND":
                        return null; // color-space chunks precede the data, none present
                }

                offset += 12 + (int)length; // length + type + data + crc
            }
            return null;
        }

        // JPEG = SOI then marker segments, an APP2 ICC_PROFILE = declared profile
        if (encoded[0] == 0xFF && encoded[1] == 0xD8)
        {
            int offset = 2;
            while (offset + 4 <= encoded.Length && encoded[offset] == 0xFF)
            {
                byte marker = encoded[offset + 1];
                if (marker == 0xD8 || marker == 0x01 || (marker >= 0xD0 && marker <= 0xD7))
                {
                    offset += 2;
                    continue;
                }
                if (marker == 0xDA || marker == 0xD9)
                    return null; // reached image data, nothing declared

                int segment = (encoded[offset + 2] << 8) | encoded[offset + 3];
                if (segment < 2)
                    return null;

                if (marker == 0xE2 && offset + 4 + 4 <= encoded.Length)
                {
                    bool icc = encoded[offset + 4] == (byte)'I' && encoded[offset + 5] == (byte)'C'
                        && encoded[offset + 6] == (byte)'C' && encoded[offset + 7] == (byte)'_';
                    if (icc)
                        return true;
                }

                offset += 2 + segment;
            }
        }

        return null;
    }

    // PERSISTENCE

    private const string KeyPrefix = "tex.";

    public void WriteTo(IDictionary<string, string> bag)
    {
        if (bag == null)
            return;
        bag[KeyPrefix + "width"] = Width.ToString(CultureInfo.InvariantCulture);
        bag[KeyPrefix + "height"] = Height.ToString(CultureInfo.InvariantCulture);
        bag[KeyPrefix + "format"] = ContentFormat.ToString();
        bag[KeyPrefix + "hasAlpha"] = HasAlpha ? "1" : "0";
        bag[KeyPrefix + "mips"] = MipCount.ToString(CultureInfo.InvariantCulture);
        bag[KeyPrefix + "sourceBytes"] = SourceBytes.ToString(CultureInfo.InvariantCulture);
        bag[KeyPrefix + "decodedBytes"] = DecodedBytes.ToString(CultureInfo.InvariantCulture);
        bag[KeyPrefix + "normalMap"] = IsNormalMap ? "1" : "0";
        bag[KeyPrefix + "hdr"] = IsHdr ? "1" : "0";
        if (Frames > 0)
            bag[KeyPrefix + "frames"] = Frames.ToString(CultureInfo.InvariantCulture);
        if (SRgb.HasValue)
            bag[KeyPrefix + "srgb"] = SRgb.Value ? "1" : "0";
        else
            bag.Remove(KeyPrefix + "srgb");
        if (!string.IsNullOrEmpty(VariantId))
            bag[KeyPrefix + "variant"] = VariantId!;
    }

    public static TextureMetadata? ReadFrom(IReadOnlyDictionary<string, string>? bag)
    {
        if (bag == null || !bag.TryGetValue(KeyPrefix + "width", out var widthRaw))
            return null;

        int ReadInt(string key, int fallback) =>
            bag.TryGetValue(KeyPrefix + key, out var raw)
            && int.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out var value)
                ? value : fallback;

        long ReadLong(string key) =>
            bag.TryGetValue(KeyPrefix + key, out var raw)
            && long.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out var value)
                ? value : 0L;

        bool ReadBool(string key) => bag.TryGetValue(KeyPrefix + key, out var raw) && raw == "1";

        if (!int.TryParse(widthRaw, NumberStyles.Integer, CultureInfo.InvariantCulture, out int width))
            return null;

        bool? srgb = bag.TryGetValue(KeyPrefix + "srgb", out var srgbRaw) ? srgbRaw == "1" : null;
        var format = bag.TryGetValue(KeyPrefix + "format", out var formatRaw)
            && Enum.TryParse<TextureFormatKind>(formatRaw, out var parsed)
                ? parsed : TextureFormatKind.Unknown;

        return new TextureMetadata
        {
            Width = width,
            Height = ReadInt("height", 0),
            ContentFormat = format,
            HasAlpha = ReadBool("hasAlpha"),
            MipCount = System.Math.Max(1, ReadInt("mips", 1)),
            SourceBytes = ReadLong("sourceBytes"),
            DecodedBytes = ReadLong("decodedBytes"),
            SRgb = srgb,
            IsNormalMap = ReadBool("normalMap"),
            IsHdr = ReadBool("hdr"),
            VariantId = bag.TryGetValue(KeyPrefix + "variant", out var variant) ? variant : null,
            Frames = System.Math.Max(0, ReadInt("frames", 0)),
        };
    }

    // standalone sidecar blob, peers fetch it so they don't have to decode
    public byte[] ToSidecarBytes()
    {
        var bag = new Dictionary<string, string>(StringComparer.Ordinal);
        WriteTo(bag);
        return System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(bag);
    }

    public static TextureMetadata? FromSidecarBytes(byte[]? bytes)
    {
        if (bytes == null || bytes.Length == 0)
            return null;
        try
        {
            var bag = System.Text.Json.JsonSerializer.Deserialize<Dictionary<string, string>>(bytes);
            return ReadFrom(bag);
        }
        catch
        {
            return null;
        }
    }

    public string DescribeFormat()
    {
        string content = ContentFormat.Label();
        if (GpuFormat is { } gpu && gpu != ContentFormat)
            return $"{content} -> {gpu.Label()}";
        return content;
    }
}
