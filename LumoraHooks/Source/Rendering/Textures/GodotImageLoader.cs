// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.IO;
using System.Xml;
using Godot;
using Lumora.Core.Assets;

namespace Lumora.Godot.Helpers;

public static class GodotImageLoader
{
    // godot spams native errors on a format mismatch even when the caller handles the return ffs, so pick one reader
    // from the bytes, never probe them all
    public static Error Load(Image image, byte[] encoded)
    {
        if (encoded == null || encoded.Length == 0)
            return Error.FileUnrecognized;

        ReadOnlySpan<byte> data = encoded;
        if (data.StartsWith(new byte[] { 0x89, 0x50, 0x4e, 0x47, 0x0d, 0x0a, 0x1a, 0x0a }))
            return image.LoadPngFromBuffer(encoded);
        if (data.StartsWith(new byte[] { 0xff, 0xd8, 0xff }))
            return image.LoadJpgFromBuffer(encoded);
        if (data.Length >= 12 && data.StartsWith("RIFF"u8) && data.Slice(8, 4).SequenceEqual("WEBP"u8))
        {
            if (WebpStill.TryExtractFirstFrame(encoded, out var still))
                encoded = still;
            return image.LoadWebpFromBuffer(encoded);
        }
        if (data.StartsWith("BM"u8))
            return image.LoadBmpFromBuffer(encoded);
        if (data.StartsWith(new byte[] { 0xab, 0x4b, 0x54, 0x58, 0x20, 0x31, 0x31, 0xbb, 0x0d, 0x0a, 0x1a, 0x0a })
            || data.StartsWith(new byte[] { 0xab, 0x4b, 0x54, 0x58, 0x20, 0x32, 0x30, 0xbb, 0x0d, 0x0a, 0x1a, 0x0a }))
            return image.LoadKtxFromBuffer(encoded);
        if (data.StartsWith("DDS "u8))
            return image.LoadDdsFromBuffer(encoded);
        if (LooksLikeTga(data))
            return image.LoadTgaFromBuffer(encoded);
        if (IsSvg(encoded))
        {
            var error = image.LoadSvgFromBuffer(encoded, 1.0f);
            if (error == Error.Ok)
                FillClearPixels(image);
            return error;
        }

        return Error.FileUnrecognized;
    }

    // The small settings and toolbar SVGs need more than 32 or 64 pixels when viewed up close.
    public static byte[]? DecodeIcon(byte[] encoded, out int width, out int height)
    {
        width = height = 0;
        if (!IsSvg(encoded)) return null;
        // a loading thread draws icons here, never once the game is quitting, see QuitGate -xlinka
        if (!Lumora.Godot.Hooks.QuitGate.TryEnter())
            return null;
        try
        {
            return DrawIcon(encoded, out width, out height);
        }
        finally
        {
            Lumora.Godot.Hooks.QuitGate.Leave();
        }
    }

    private static byte[]? DrawIcon(byte[] encoded, out int width, out int height)
    {
        width = height = 0;
        using var image = new Image();
        if (image.LoadSvgFromBuffer(encoded) != Error.Ok) return null;
        int edge = System.Math.Max(image.GetWidth(), image.GetHeight());
        if (edge is > 0 and < 128 && image.LoadSvgFromBuffer(encoded, 128f / edge) != Error.Ok)
            return null;
        if (image.GetFormat() != Image.Format.Rgba8)
            image.Convert(Image.Format.Rgba8);
        FillClearPixels(image);
        width = image.GetWidth();
        height = image.GetHeight();
        return PixelsOf(image);
    }

    // GetData hands back a fresh managed copy of the whole picture, a 4k one is 64 MB of large-heap garbage per call
    // and a heavy avatar made gigabytes of them. this reads the picture's own buffer and copies it into one from
    // PixelBuffers that goes round again once uploaded. exact size, like GetData. any surprise falls back to GetData
    // -xlinka
    public static unsafe byte[] PixelsOf(Image image)
    {
        if (!PixelBuffers.Enabled)
            return image.GetData();
        long expected = image.GetDataSize();
        if (expected < 85_000 || expected > int.MaxValue)
            return image.GetData();
        try
        {
            using var data = image.Call(Image.MethodName.GetData);
            if (data.VariantType != Variant.Type.PackedByteArray)
                return image.GetData();
            var copy = data.CopyNativeVariant();
            try
            {
                var packed = global::Godot.NativeInterop.NativeFuncs.godotsharp_variant_as_packed_byte_array(in copy);
                try
                {
                    int size = packed.Size;
                    if (size != expected || packed.Buffer == null)
                        return image.GetData();
                    var pixels = PixelBuffers.Rent(size);
                    new ReadOnlySpan<byte>(packed.Buffer, size).CopyTo(pixels);
                    return pixels;
                }
                finally
                {
                    packed.Dispose();
                }
            }
            finally
            {
                copy.Dispose();
            }
        }
        catch (Exception)
        {
            return image.GetData();
        }
    }

    // the rasteriser leaves clear pixels black and filtering/mips bleed it into every edge as a shitty dark rim
    // clear pixels take the colour of the nearest inked one, alpha untouched -xlinka
    private static void FillClearPixels(Image image)
    {
        if (image.GetFormat() != Image.Format.Rgba8 || image.HasMipmaps())
            return;
        int width = image.GetWidth();
        int height = image.GetHeight();
        int count = width * height;
        byte[] data = image.GetData();
        var reached = new bool[count];
        var queue = new int[count];
        int head = 0, tail = 0;
        for (int i = 0; i < count; i++)
        {
            if (data[i * 4 + 3] == 0)
                continue;
            reached[i] = true;
            queue[tail++] = i;
        }
        if (tail == 0 || tail == count)
            return;

        void Reach(int from, int to)
        {
            if (reached[to])
                return;
            reached[to] = true;
            data[to * 4] = data[from * 4];
            data[to * 4 + 1] = data[from * 4 + 1];
            data[to * 4 + 2] = data[from * 4 + 2];
            queue[tail++] = to;
        }

        while (head < tail)
        {
            int i = queue[head++];
            int x = i % width;
            if (x > 0) Reach(i, i - 1);
            if (x < width - 1) Reach(i, i + 1);
            if (i >= width) Reach(i, i - width);
            if (i < count - width) Reach(i, i + width);
        }
        image.SetData(width, height, false, Image.Format.Rgba8, data);
    }

    private static bool LooksLikeTga(ReadOnlySpan<byte> data)
    {
        // old TGAs have no signature because TGA is cursed, check the header, dont require the v2 footer
        if (data.Length < 18 || data[1] > 1
            || (data[12] | data[13]) == 0 || (data[14] | data[15]) == 0
            || data[16] is not (8 or 16 or 24 or 32))
            return false;

        return data[2] switch
        {
            1 or 9 => data[1] == 1 && data[16] == 8 && data[7] == 24,
            2 or 10 => data[1] == 0 && data[16] is 16 or 24 or 32,
            3 or 11 => data[1] == 0 && data[16] is 8 or 16,
            _ => false,
        };
    }

    private static bool IsSvg(byte[] encoded)
    {
        try
        {
            // root element only, copes with BOM, xml declaration, comments and doctypes, never takes an HTML error
            // page for an SVG and never resolves a DTD
            using var stream = new MemoryStream(encoded, writable: false);
            using var reader = XmlReader.Create(stream, new XmlReaderSettings
            {
                DtdProcessing = DtdProcessing.Ignore,
                XmlResolver = null,
            });
            return reader.MoveToContent() == XmlNodeType.Element && reader.LocalName == "svg"
                && (reader.NamespaceURI.Length == 0 || reader.NamespaceURI == "http://www.w3.org/2000/svg");
        }
        catch (XmlException)
        {
            return false;
        }
    }
}
