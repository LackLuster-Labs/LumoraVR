// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Buffers.Binary;
using System.Globalization;
using System.IO;
using System.Threading.Tasks;
using Lumora.Core.Photos;

namespace Lumora.Core.Assets.Interop.Unity;

// a texture saved inside an asset file, top level of its first picture as RGBA8 or RGBA half, rows turned top down - xlinka
internal sealed class UnityTexturePixels
{
    public const int TextureClass = 28;
    public const int SpriteClass = 213;
    private const int MaxDimension = 16384;

    public string Name = "";
    public int Width, Height;
    public byte[] Pixels = Array.Empty<byte>();
    public bool Hdr;
    public bool Linear;
    public bool Mipmaps;
    public int WrapU, WrapV;
    public int Format;

    // the format's name when its pixels are not read, null when it decoded or failed for another reason
    public static UnityTexturePixels? Decode(UnityNode body, out string? unsupported)
    {
        unsupported = null;
        int width = body["m_Width"]?.Int() ?? 0, height = body["m_Height"]?.Int() ?? 0;
        int format = body["m_TextureFormat"]?.Int() ?? 0;
        if (width <= 0 || height <= 0 || width > MaxDimension || height > MaxDimension)
            return null;
        if (!Readable(format))
        {
            unsupported = FormatName(format);
            return null;
        }
        var data = Data(body);
        if (data.Length == 0)
            return null;
        var settings = body["m_TextureSettings"];
        int wrap = settings?["m_WrapMode"]?.Int(0) ?? 0;
        var texture = new UnityTexturePixels
        {
            Name = body["m_Name"]?.Text ?? "",
            Width = width,
            Height = height,
            Format = format,
            Linear = (body["m_ColorSpace"]?.Int(1) ?? 1) == 0,
            Mipmaps = (body["m_MipCount"]?.Int(1) ?? (body["m_MipMap"]?.Int() == 1 ? 2 : 1)) > 1,
            WrapU = settings?["m_WrapU"]?.Int(wrap) ?? wrap,
            WrapV = settings?["m_WrapV"]?.Int(wrap) ?? wrap,
        };
        texture.Hdr = format is 15 or 16 or 17 or 18 or 19 or 20 or 22 or 24;
        var pixels = texture.Hdr ? DecodeHalf(data, width, height, format) : DecodeRgba(data, width, height, format);
        if (pixels == null)
            return null;
        FlipRows(pixels, width, height, texture.Hdr ? 8 : 4);
        texture.Pixels = pixels;
        return texture;
    }

    // a sprite saved on its own, the part of the texture it points at, rows top down like the rest
    public static UnityTexturePixels? DecodeSprite(UnityPackageArchive archive, UnityNode sprite, out string? unsupported)
    {
        unsupported = null;
        var key = sprite["m_RD"]?["texture"]?.Ref.Guid;
        var rect = sprite["m_RD"]?["textureRect"] ?? sprite["m_Rect"];
        if (key == null || rect == null || archive.Find(key) is not { File: { } file } asset)
            return null;
        UnityTexturePixels? texture;
        if (UnityPackageArchive.IsSavedAsset(asset))
            texture = archive.ObjectDocument(key, TextureClass) is { ClassId: TextureClass } doc ? Decode(doc.Body, out unsupported) : null;
        else
        {
            byte[]? rgba;
            int sourceWidth, sourceHeight;
            try
            {
                rgba = TextureVariantStore.DecodeRgba(File.ReadAllBytes(file), out sourceWidth, out sourceHeight);
            }
            catch (Exception ex) when (ex is InvalidDataException or IOException or NotSupportedException or ArgumentException)
            {
                return null;
            }
            texture = rgba == null || sourceWidth <= 0 || sourceHeight <= 0 ? null
                : new UnityTexturePixels { Width = sourceWidth, Height = sourceHeight, Pixels = rgba, Mipmaps = true };
        }
        if (texture == null || texture.Hdr)
            return null;
        int x = System.Math.Clamp((int)MathF.Round(rect["x"]?.Float() ?? 0f), 0, texture.Width);
        int y = System.Math.Clamp((int)MathF.Round(rect["y"]?.Float() ?? 0f), 0, texture.Height);
        int w = System.Math.Clamp((int)MathF.Round(rect["width"]?.Float() ?? 0f), 0, texture.Width - x);
        int h = System.Math.Clamp((int)MathF.Round(rect["height"]?.Float() ?? 0f), 0, texture.Height - y);
        if (w <= 0 || h <= 0)
            return null;
        string name = sprite["m_Name"]?.Text ?? texture.Name;
        if (w == texture.Width && h == texture.Height)
        {
            texture.Name = name;
            return texture;
        }
        // the rect counts rows from the bottom
        var cropped = new byte[w * h * 4];
        int top = texture.Height - (y + h);
        for (int row = 0; row < h; row++)
            Buffer.BlockCopy(texture.Pixels, ((top + row) * texture.Width + x) * 4, cropped, row * w * 4, w * 4);
        return new UnityTexturePixels
        {
            Name = name,
            Width = w,
            Height = h,
            Pixels = cropped,
            Linear = texture.Linear,
            Mipmaps = texture.Mipmaps,
            WrapU = 1,
            WrapV = 1,
            Format = texture.Format,
        };
    }

    // the picture as a file our image path reads, PNG or for high range EXR
    public (byte[] File, string Extension) Encode()
        => Hdr ? (ExrWriter.WriteHalfRgb(Pixels, Width, Height), ".exr") : (PhotoEncoder.Png(Pixels, Width, Height), ".png");

    // a normal map stored as two channels gets its third back
    public void RebuildNormalBlue()
    {
        if (Hdr || Format != 27)
            return;
        for (int i = 0; i < Pixels.Length; i += 4)
        {
            float x = Pixels[i] / 127.5f - 1f, y = Pixels[i + 1] / 127.5f - 1f;
            float z = MathF.Sqrt(MathF.Max(0f, 1f - x * x - y * y));
            Pixels[i + 2] = (byte)System.Math.Clamp((int)MathF.Round((z * 0.5f + 0.5f) * 255f), 0, 255);
        }
    }

    // stored bytes, a binary file keeps them as a slice, the text form as one hex run
    private static ReadOnlySpan<byte> Data(UnityNode body)
    {
        var raw = body["_typelessdata"];
        if (raw is UnityBlob blob)
            return blob.Bytes;
        var hex = raw?.Text;
        if (string.IsNullOrEmpty(hex) || (hex.Length & 1) != 0)
            return ReadOnlySpan<byte>.Empty;
        try
        {
            return Convert.FromHexString(hex);
        }
        catch (FormatException)
        {
            return ReadOnlySpan<byte>.Empty;
        }
    }

    private static bool Readable(int format) => format is 1 or 2 or 3 or 4 or 5 or 7 or 9 or 10 or 11 or 12 or 13 or 14 or 15 or 16 or 17 or 18
        or 19 or 20 or 22 or 24 or 25 or 26 or 27 or 28 or 29 or 62 or 63 or 72 or 73 or 74;

    private static int BytesPerPixel(int format) => format switch
    {
        1 or 63 => 1,
        2 or 7 or 9 or 13 or 62 or 15 => 2,
        3 => 3,
        4 or 5 or 14 or 16 or 18 or 22 or 72 => 4,
        73 => 6,
        17 or 19 or 74 => 8,
        20 => 16,
        _ => 0,
    };

    private static byte[]? DecodeRgba(ReadOnlySpan<byte> data, int width, int height, int format)
    {
        switch (format)
        {
            case 10:
                return BlockDecoder.DecodeRgba8(data, width, height, BlockDecoder.Kind.Bc1);
            case 11:
                return BlockDecoder.DecodeRgba8(data, width, height, BlockDecoder.Kind.Bc2);
            case 12:
                return BlockDecoder.DecodeRgba8(data, width, height, BlockDecoder.Kind.Bc3);
            case 26:
                return BlockDecoder.DecodeRgba8(data, width, height, BlockDecoder.Kind.Bc4);
            case 27:
                return BlockDecoder.DecodeRgba8(data, width, height, BlockDecoder.Kind.Bc5);
            case 25:
                return BlockDecoder.DecodeRgba8(data, width, height, BlockDecoder.Kind.Bc7);
            case 28:
            case 29:
                {
                    var blocks = CrnTranscoder.Transcode(data.ToArray(), out var header);
                    if (blocks == null || header.Width != width || header.Height != height)
                        return null;
                    return BlockDecoder.DecodeRgba8(blocks, width, height, format == 28 ? BlockDecoder.Kind.Bc1 : BlockDecoder.Kind.Bc3);
                }
        }
        int size = BytesPerPixel(format);
        long count = (long)width * height;
        if (size == 0 || data.Length < count * size)
            return null;
        var rgba = new byte[count * 4];
        for (long i = 0; i < count; i++)
        {
            var p = data.Slice((int)(i * size), size);
            int o = (int)(i * 4);
            switch (format)
            {
                case 1:
                    // white under the alpha, our text and unlit materials tint by rgb so black here gives black glyph boxes - xlinka
                    Put(rgba, o, 255, 255, 255, p[0]);
                    break;
                case 2:
                    {
                        int v = BinaryPrimitives.ReadUInt16LittleEndian(p);
                        Put(rgba, o, Nibble(v >> 8), Nibble(v >> 4), Nibble(v), Nibble(v >> 12));
                        break;
                    }
                case 13:
                    {
                        int v = BinaryPrimitives.ReadUInt16LittleEndian(p);
                        Put(rgba, o, Nibble(v >> 12), Nibble(v >> 8), Nibble(v >> 4), Nibble(v));
                        break;
                    }
                case 3:
                    Put(rgba, o, p[0], p[1], p[2], 255);
                    break;
                case 4:
                    Put(rgba, o, p[0], p[1], p[2], p[3]);
                    break;
                case 5:
                    Put(rgba, o, p[1], p[2], p[3], p[0]);
                    break;
                case 14:
                    Put(rgba, o, p[2], p[1], p[0], p[3]);
                    break;
                case 7:
                    {
                        int v = BinaryPrimitives.ReadUInt16LittleEndian(p);
                        int r = (v >> 11) & 31, g = (v >> 5) & 63, b = v & 31;
                        Put(rgba, o, (byte)((r << 3) | (r >> 2)), (byte)((g << 2) | (g >> 4)), (byte)((b << 3) | (b >> 2)), 255);
                        break;
                    }
                case 63:
                    Put(rgba, o, p[0], 0, 0, 255);
                    break;
                case 62:
                    Put(rgba, o, p[0], p[1], 0, 255);
                    break;
                case 9:
                    Put(rgba, o, Wide(p, 0), 0, 0, 255);
                    break;
                case 72:
                    Put(rgba, o, Wide(p, 0), Wide(p, 2), 0, 255);
                    break;
                case 73:
                    Put(rgba, o, Wide(p, 0), Wide(p, 2), Wide(p, 4), 255);
                    break;
                case 74:
                    Put(rgba, o, Wide(p, 0), Wide(p, 2), Wide(p, 4), Wide(p, 6));
                    break;
                default:
                    return null;
            }
        }
        return rgba;
    }

    private static byte[]? DecodeHalf(ReadOnlySpan<byte> data, int width, int height, int format)
    {
        if (format == 24)
            return BlockDecoder.DecodeBc6H(data, width, height);
        int size = BytesPerPixel(format);
        long count = (long)width * height;
        if (size == 0 || data.Length < count * size)
            return null;
        var half = new byte[count * 8];
        Span<float> c = stackalloc float[4];
        for (long i = 0; i < count; i++)
        {
            var p = data.Slice((int)(i * size), size);
            c[0] = c[1] = c[2] = 0f;
            c[3] = 1f;
            switch (format)
            {
                case 15: c[0] = Half(p, 0); break;
                case 16: c[0] = Half(p, 0); c[1] = Half(p, 2); break;
                case 17: c[0] = Half(p, 0); c[1] = Half(p, 2); c[2] = Half(p, 4); c[3] = Half(p, 6); break;
                case 18: c[0] = Single(p, 0); break;
                case 19: c[0] = Single(p, 0); c[1] = Single(p, 4); break;
                case 20: c[0] = Single(p, 0); c[1] = Single(p, 4); c[2] = Single(p, 8); c[3] = Single(p, 12); break;
                case 22:
                    {
                        uint v = BinaryPrimitives.ReadUInt32LittleEndian(p);
                        float scale = MathF.Pow(2f, (int)(v >> 27) - 15 - 9);
                        c[0] = (v & 511) * scale;
                        c[1] = ((v >> 9) & 511) * scale;
                        c[2] = ((v >> 18) & 511) * scale;
                        break;
                    }
                default:
                    return null;
            }
            for (int ch = 0; ch < 4; ch++)
                BinaryPrimitives.WriteUInt16LittleEndian(half.AsSpan((int)(i * 8 + ch * 2)), ExrDecoder.HalfBits(c[ch]));
        }
        return half;
    }

    private static void Put(byte[] rgba, int at, byte r, byte g, byte b, byte a)
    {
        rgba[at] = r;
        rgba[at + 1] = g;
        rgba[at + 2] = b;
        rgba[at + 3] = a;
    }

    private static byte Nibble(int v) => (byte)((v & 15) * 17);

    private static byte Wide(ReadOnlySpan<byte> p, int at) => (byte)((BinaryPrimitives.ReadUInt16LittleEndian(p[at..]) * 255 + 32767) / 65535);

    private static float Half(ReadOnlySpan<byte> p, int at) => Clean((float)BinaryPrimitives.ReadHalfLittleEndian(p[at..]));

    private static float Single(ReadOnlySpan<byte> p, int at) => Clean(BinaryPrimitives.ReadSingleLittleEndian(p[at..]));

    private static float Clean(float v) => float.IsNaN(v) ? 0f : System.Math.Clamp(v, -65504f, 65504f);

    private static void FlipRows(byte[] pixels, int width, int height, int pixel)
    {
        int row = width * pixel;
        var scratch = new byte[row];
        for (int top = 0, bottom = height - 1; top < bottom; top++, bottom--)
        {
            Buffer.BlockCopy(pixels, top * row, scratch, 0, row);
            Buffer.BlockCopy(pixels, bottom * row, pixels, top * row, row);
            Buffer.BlockCopy(scratch, 0, pixels, bottom * row, row);
        }
    }

    private static string FormatName(int format) => format switch
    {
        21 => "YUY2",
        30 => "PVRTC RGB2",
        31 => "PVRTC RGBA2",
        32 => "PVRTC RGB4",
        33 => "PVRTC RGBA4",
        34 => "ETC RGB4",
        41 => "EAC R",
        42 => "EAC R signed",
        43 => "EAC RG",
        44 => "EAC RG signed",
        45 => "ETC2 RGB",
        46 => "ETC2 RGBA1",
        47 => "ETC2 RGBA8",
        >= 48 and <= 53 => "ASTC " + AstcBlock(format - 48),
        60 or 61 => "ETC (3DS)",
        64 => "ETC RGB4 crunched",
        65 => "ETC2 RGBA8 crunched",
        >= 66 and <= 71 => "ASTC HDR " + AstcBlock(format - 66),
        >= 75 and <= 82 => "signed " + (format switch { 75 => "R8", 76 => "RG16", 77 => "RGB24", 78 => "RGBA32", 79 => "R16", 80 => "RG32", 81 => "RGB48", _ => "RGBA64" }),
        _ => "format " + format.ToString(CultureInfo.InvariantCulture),
    };

    private static string AstcBlock(int step) => step switch { 0 => "4x4", 1 => "5x5", 2 => "6x6", 3 => "8x8", 4 => "10x10", _ => "12x12" };

    // filed like a package picture, the local store when there is one, else beside the extracted files
    public static async Task<Uri?> SaveAsync(UnityPackageArchive archive, string key, byte[] file, string extension, LocalDB? localDB)
    {
        if (localDB != null)
        {
            var local = await localDB.SaveAssetAsync(file, extension).ConfigureAwait(false);
            if (string.IsNullOrEmpty(local))
                return null;
            return new Uri(extension == ".png" ? await TextureStorage.ForTransferAsync(localDB, local).ConfigureAwait(false) : local);
        }
        var folder = Path.Combine(archive.Root, ".decoded");
        Directory.CreateDirectory(folder);
        var path = Path.Combine(folder, key.Replace(':', '_') + extension);
        await File.WriteAllBytesAsync(path, file).ConfigureAwait(false);
        return new Uri(path);
    }
}
