// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Runtime.CompilerServices;
using Lumora.Core.Assets;

namespace Lumora.Godot.Hooks;

// a look at a stored lightmap for previews and cards. only the first light layer is read, a strip at a time out of the
// decompressor, and the stream stops there, so a big atlas is never inflated whole for it. any thread - xlinka
internal static partial class LightmapStorage
{
    // block rows decoded together, 64 texel rows
    private const int PictureStrip = 16;

#pragma warning disable CA2255
    [ModuleInitializer]
    internal static void LinkPicture() => LightmapPicture.Reader = Picture;
#pragma warning restore CA2255

    // null for a file this reader can't take apart, the whole document route has no picture
    internal static LightmapPicture? Picture(byte[] bytes, int side)
    {
        if (!Variants.Streams || bytes.Length < 8)
            return null;
        using var input = new MemoryStream(bytes, false);
        using var reader = new BinaryReader(input);
        if (reader.ReadInt32() != Magic)
            return null;
        int size = reader.ReadInt32();
        if (size <= 0 || size > LightmapAsset.MaxBytes)
            return null;
        using var zip = new BrotliStream(input, CompressionMode.Decompress);
        var doc = new VariantReader(zip, size);
        try
        {
            int keys = doc.Dictionary(), version = 0;
            bool? directional = null;
            for (int k = 0; k < keys; k++)
            {
                switch (doc.Text())
                {
                    case "version" when k == 0:
                        version = doc.Int();
                        if (version is not (1 or 2))
                            return null;
                        break;
                    case "directional" when version != 0 && directional == null:
                        directional = doc.Bool();
                        break;
                    case "light" when version != 0 && directional != null:
                        return FirstLight(doc, version, directional.Value, bytes.LongLength, System.Math.Clamp(side, 16, 1024));
                    default:
                        return null;
                }
            }
            return null;
        }
        catch (Unstreamable)
        {
            return null;
        }
    }

    private static LightmapPicture? FirstLight(VariantReader doc, int version, bool directional, long fileBytes, int side)
    {
        int layers = doc.List();
        if (layers < 1 || layers > 256)
            return null;
        int fields = doc.Dictionary(), w = 0, h = 0;
        string? format = null;
        for (int f = 0; f < fields; f++)
        {
            string key = doc.Text();
            if (key == "w") w = doc.Int();
            else if (key == "h") h = doc.Int();
            else if (key == "format") format = doc.Text();
            else if (key == "pixels" && f == fields - 1)
            {
                string kind = version >= 2 && format != null ? format : HalfFloat;
                int length = doc.Bytes();
                if (w < 1 || h < 1 || w > 8192 || h > 8192 || kind is not (HalfFloat or BlockUnsigned or BlockSigned)
                    || LayerBytes(kind, w, h) != length)
                    throw new InvalidDataException("Invalid lightmap image");
                var shrunk = new Shrunk(w, h, side);
                if (kind == HalfFloat)
                    HalfRows(doc, shrunk, w, h);
                else
                    BlockRows(doc, shrunk, w, h, kind == BlockSigned);
                return shrunk.Tone(w, h, layers, directional, kind != HalfFloat, fileBytes);
            }
            else return null;
        }
        return null;
    }

    private static void HalfRows(VariantReader doc, Shrunk into, int w, int h)
    {
        var row = new byte[w * 8];
        for (int y = 0; y < h; y++)
        {
            doc.Exactly(row);
            into.Add(row, w, y, 1);
        }
    }

    private static void BlockRows(VariantReader doc, Shrunk into, int w, int h, bool signed)
    {
        int across = (w + 3) / 4, down = (h + 3) / 4;
        var blocks = new byte[across * 16 * PictureStrip];
        var texels = new byte[w * 4 * PictureStrip * 8];
        for (int by = 0; by < down; by += PictureStrip)
        {
            int rows = System.Math.Min(PictureStrip, down - by);
            var strip = rows == PictureStrip ? blocks : new byte[across * 16 * rows];
            doc.Exactly(strip);
            int top = by * 4, tall = System.Math.Min(rows * 4, h - top);
            Bc6hDecoder.Decode(strip, w, tall, signed, false, texels);
            into.Add(texels, w, top, tall);
        }
    }

    // box filtered down to the picture size, then lit so the bright end of what the bake lit sits near white. unused
    // atlas space is black and stays out of that measure - xlinka
    private sealed class Shrunk
    {
        private readonly int _width, _height;
        private readonly int[] _column;
        private readonly float[] _sum;
        private readonly int[] _count;
        private readonly int _layerHeight;

        public Shrunk(int w, int h, int side)
        {
            float scale = System.Math.Max(1f, System.Math.Max(w, h) / (float)side);
            _width = System.Math.Max(1, (int)MathF.Round(w / scale));
            _height = System.Math.Max(1, (int)MathF.Round(h / scale));
            _layerHeight = h;
            _column = new int[w];
            for (int x = 0; x < w; x++)
                _column[x] = System.Math.Min(_width - 1, (int)((long)x * _width / w));
            _sum = new float[_width * _height * 3];
            _count = new int[_width * _height];
        }

        // rows of half float texels, four halves each, starting at texel row top
        public void Add(byte[] texels, int w, int top, int rows)
        {
            for (int y = 0; y < rows; y++)
            {
                int py = System.Math.Min(_height - 1, (int)((long)(top + y) * _height / _layerHeight));
                int line = py * _width;
                var row = texels.AsSpan(y * w * 8, w * 8);
                for (int x = 0; x < w; x++)
                {
                    int at = line + _column[x];
                    var texel = row.Slice(x * 8, 8);
                    _sum[at * 3] += Light(texel, 0);
                    _sum[at * 3 + 1] += Light(texel, 2);
                    _sum[at * 3 + 2] += Light(texel, 4);
                    _count[at]++;
                }
            }
        }

        private static float Light(ReadOnlySpan<byte> texel, int offset)
        {
            float value = (float)BitConverter.UInt16BitsToHalf((ushort)(texel[offset] | texel[offset + 1] << 8));
            return float.IsFinite(value) && value > 0f ? value : 0f;
        }

        public LightmapPicture Tone(int w, int h, int layers, bool directional, bool blocks, long fileBytes)
        {
            int pixels = _width * _height;
            var lit = new List<float>(pixels);
            for (int i = 0; i < pixels; i++)
            {
                if (_count[i] == 0)
                    continue;
                float n = _count[i];
                _sum[i * 3] /= n;
                _sum[i * 3 + 1] /= n;
                _sum[i * 3 + 2] /= n;
                float luminance = 0.2126f * _sum[i * 3] + 0.7152f * _sum[i * 3 + 1] + 0.0722f * _sum[i * 3 + 2];
                if (luminance > 1e-5f)
                    lit.Add(luminance);
            }
            float exposure = 1f;
            if (lit.Count > 0)
            {
                lit.Sort();
                float bright = lit[System.Math.Min(lit.Count - 1, (int)(lit.Count * 0.97f))];
                if (bright > 1e-6f)
                    exposure = Knee / bright;
            }
            var bytes = new byte[pixels * 4];
            for (int i = 0; i < pixels; i++)
            {
                bytes[i * 4] = Encode(_sum[i * 3] * exposure);
                bytes[i * 4 + 1] = Encode(_sum[i * 3 + 1] * exposure);
                bytes[i * 4 + 2] = Encode(_sum[i * 3 + 2] * exposure);
                bytes[i * 4 + 3] = 255;
            }
            return new LightmapPicture(_width, _height, w, h, layers, directional, blocks, MathF.Log2(exposure), fileBytes, bytes);
        }

        // where the bright end lands on the curve, just short of white
        private const float Knee = 1.8f;

        // a soft shoulder that reaches white at two, then the picture's colour encoding
        private static byte Encode(float light)
        {
            float x = light * (1f + light * 0.25f) / (1f + light);
            x = System.Math.Clamp(x, 0f, 1f);
            float encoded = x <= 0.0031308f ? 12.92f * x : 1.055f * MathF.Pow(x, 1f / 2.4f) - 0.055f;
            return (byte)(System.Math.Clamp(encoded, 0f, 1f) * 255f + 0.5f);
        }
    }
}
