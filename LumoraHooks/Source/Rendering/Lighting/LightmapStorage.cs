// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using Godot;
using Lumora.Core.Assets;
using GArray = Godot.Collections.Array;
using GDict = Godot.Collections.Dictionary;

namespace Lumora.Godot.Hooks;

// no ResourceLoader, world assets must never instantiate scripts or arbitrary godot objects
// v1 is half floats at 8 bytes a texel, v2 stores light layers bc6h at 1, builds without the encoder write v1 - xlinka
internal static partial class LightmapStorage
{
    private const string HalfFloat = "rgbah";
    private const string BlockUnsigned = "bc6h";
    private const string BlockSigned = "bc6h-signed";
    // the sun's shadowmask, one byte a texel, 255 lit - xlinka
    private const string MaskByte = "r8";
    private const int Magic = 0x314D4C4C;

    // the file is godot's var_to_bytes of one dictionary, brotli'd. it used to be built whole, every layer copied out
    // to managed memory then the document then its bytes then the round trip, a 0.3 m world was 1.6 GB over its own
    // size in the save. now each layer goes straight into the compressor and is let go - xlinka
    public static byte[] Write(LightmapGIData data, bool compress, out bool compressed, out long stored,
        Action<int, int>? progress = null, Func<bool>? stop = null, Action<int, Image>? seen = null)
    {
        if (!Variants.Streams) return WriteWhole(data, compress, out compressed, out stored, progress, stop, seen);
        if (compress && Stream(data, true, out stored, progress, stop, seen) is { } blocks)
        {
            compressed = true;
            return blocks;
        }
        compressed = false;
        return Stream(data, false, out stored, progress, stop, seen)!;
    }

    // null when the encoder refused a layer, the caller starts over as half floats - xlinka
    private static byte[]? Stream(LightmapGIData data, bool compress, out long stored, Action<int, int>? progress, Func<bool>? stop,
        Action<int, Image>? seen)
    {
        stored = 0;
        var output = new Pieces();
        var light = data.GetLightmapTextures();
        var mask = data.GetShadowmaskTextures();
        Span<byte> head = stackalloc byte[8];
        BinaryPrimitives.WriteInt32LittleEndian(head, Magic);
        output.Write(head);
        using (var zip = new BrotliStream(output, CompressionLevel.Fastest, true))
        {
            var doc = new VariantWriter(zip);
            doc.Dictionary(5);
            doc.Value("version");
            doc.Value(compress ? 2 : 1);
            doc.Value("directional");
            doc.Value(data.IsUsingSphericalHarmonics());
            try
            {
                doc.Value("light");
                if (!Layers(doc, light, compress, progress, stop, seen)) return null;
                doc.Value("mask");
                MaskLayers(doc, mask, stop);
                doc.Value("probes");
                doc.Value(data.Call("_get_probe_data"));
                stored = doc.Written;
            }
            finally
            {
                // the arrays hold the atlas on the card till they are let go - xlinka
                ((GArray)light).Dispose();
                ((GArray)mask).Dispose();
            }
        }
        output.Patch(4, (int)stored);
        return output.Join();
    }

    // every light layer compresses or none does since one texture array takes one format
    // seen gets each layer straight out of godot before its converted - xlinka
    private static bool Layers(VariantWriter doc, global::Godot.Collections.Array<TextureLayered> textures, bool compress,
        Action<int, int>? progress, Func<bool>? stop, Action<int, Image>? seen)
    {
        int total = textures.Sum(t => t.GetLayers()), done = 0;
        byte[]? strip = null;
        doc.List(total);
        foreach (var texture in textures)
            for (int i = 0; i < texture.GetLayers(); i++)
            {
                if (stop?.Invoke() == true) throw new OperationCanceledException();
                using var image = texture.GetLayerData(i);
                if (image.IsCompressed() && image.Decompress() != Error.Ok) throw new InvalidDataException("Compressed atlas could not be read");
                image.ClearMipmaps();
                seen?.Invoke(done, image);
                int width = image.GetWidth(), height = image.GetHeight();
                if (compress && (width % 4 != 0 || height % 4 != 0)) return false;
                int length = checked((int)LayerBytes(compress ? BlockUnsigned : HalfFloat, width, height));
                doc.Dictionary(4);
                doc.Value("w");
                doc.Value(width);
                doc.Value("h");
                doc.Value(height);
                doc.Value("format");
                doc.Value(compress ? BlockUnsigned : HalfFloat);
                doc.Value("pixels");
                doc.Bytes(length);
                if (compress)
                {
                    image.Convert(Image.Format.Rgbh);
                    if (!Blocks(image, doc, stop, ref strip)) return false;
                }
                else
                {
                    image.Convert(Image.Format.Rgbah);
                    Bands(image, doc);
                }
                doc.Pad(length);
                progress?.Invoke(++done, total);
            }
        return true;
    }

    // cvtt grabs every worker for one image and the frame sits behind it, a whole page froze the view for seconds
    // so its 64 texel squares one at a time - xlinka
    private const int Square = 64;

    // a row of squares at a time into one reused strip, the page itself is never copied out of godot - xlinka
    private static bool Blocks(Image page, VariantWriter doc, Func<bool>? stop, ref byte[]? strip)
    {
        int width = page.GetWidth(), height = page.GetHeight();
        int across = width / 4;
        if (strip?.Length != across * (Square / 4) * 16) strip = new byte[across * (Square / 4) * 16];
        for (int y = 0; y < height; y += Square)
        {
            int h = System.Math.Min(Square, height - y);
            for (int x = 0; x < width; x += Square)
            {
                if (stop?.Invoke() == true) throw new OperationCanceledException();
                int w = System.Math.Min(Square, width - x);
                using var square = page.GetRegion(new Rect2I(x, y, w, h));
                // denoiser spits out tiny negatives sometimes, floored so every square stays the unsigned format - xlinka
                var texels = square.GetData();
                var half = System.Runtime.InteropServices.MemoryMarshal.Cast<byte, Half>(texels.AsSpan());
                bool floored = false;
                for (int i = 0; i < half.Length; i++)
                    if (Half.IsNegative(half[i]) || Half.IsNaN(half[i])) { half[i] = Half.Zero; floored = true; }
                using var clean = floored ? Image.CreateFromData(w, h, false, Image.Format.Rgbh, texels) : null;
                var from = clean ?? square;
                if (from.Compress(Image.CompressMode.Bptc, Image.CompressSource.Generic) != Error.Ok
                    || from.GetFormat() != Image.Format.BptcRgbfu) return false;
                var packed = from.GetData();
                int rowBytes = w / 4 * 16;
                if (packed.Length < rowBytes * (h / 4)) return false;
                for (int row = 0; row < h / 4; row++)
                    Buffer.BlockCopy(packed, row * rowBytes, strip, (row * across + x / 4) * 16, rowBytes);
            }
            doc.Raw(strip.AsSpan(0, h / 4 * across * 16));
        }
        return true;
    }

    // a mask page each light page, kept as the bake made it, block compression bought too little for the decode path
    // a chip without the format would need - xlinka
    private static void MaskLayers(VariantWriter doc, global::Godot.Collections.Array<TextureLayered> textures, Func<bool>? stop)
    {
        doc.List(textures.Sum(t => t.GetLayers()));
        foreach (var texture in textures)
            for (int i = 0; i < texture.GetLayers(); i++)
            {
                if (stop?.Invoke() == true) throw new OperationCanceledException();
                using var image = MaskImage(texture, i);
                int width = image.GetWidth(), height = image.GetHeight();
                int length = checked((int)LayerBytes(MaskByte, width, height));
                doc.Dictionary(4);
                doc.Value("w");
                doc.Value(width);
                doc.Value("h");
                doc.Value(height);
                doc.Value("format");
                doc.Value(MaskByte);
                doc.Value("pixels");
                doc.Bytes(length);
                Bands(image, doc, 1);
                doc.Pad(length);
            }
    }

    private static Image MaskImage(TextureLayered texture, int layer)
    {
        var image = texture.GetLayerData(layer);
        if (image.IsCompressed() && image.Decompress() != Error.Ok)
        {
            image.Dispose();
            throw new InvalidDataException("Compressed shadowmask could not be read");
        }
        image.ClearMipmaps();
        if (image.GetFormat() != Image.Format.R8) image.Convert(Image.Format.R8);
        return image;
    }

    // rows in bands under the large object size, same bytes as the whole page - xlinka
    private static void Bands(Image page, VariantWriter doc, int texelBytes = 8)
    {
        int width = page.GetWidth(), height = page.GetHeight();
        int rows = System.Math.Max(1, 65536 / (width * texelBytes));
        for (int y = 0; y < height; y += rows)
        {
            using var band = page.GetRegion(new Rect2I(0, y, width, System.Math.Min(rows, height - y)));
            doc.Raw(band.GetData());
        }
    }

    // reading inflates and checks on any thread, Build uploads on main only. a 160 MB atlas uploaded from a worker
    // mid-frame was followed by a graphics driver crash - xlinka
    internal sealed class Parsed(bool directional, global::Godot.Collections.Array<Image> light, global::Godot.Collections.Array<Image> mask,
        GDict probe, bool decoded, long fileBytes) : IDisposable
    {
        public readonly long FileBytes = fileBytes;
        public readonly bool Directional = directional;
        public readonly global::Godot.Collections.Array<Image> Light = light;
        public readonly global::Godot.Collections.Array<Image> Mask = mask;
        public readonly GDict Probe = probe;
        public readonly bool Decoded = decoded;

        public bool Compressed => Decoded || Light.Count > 0 && Light[0].IsCompressed();

        public void Dispose()
        {
            foreach (var image in Light) image.Dispose();
            foreach (var image in Mask) image.Dispose();
        }
    }

    // decode turns block layers into half floats here, for a graphics chip that cant sample them - xlinka
    public static Parsed Parse(byte[] bytes, bool decode = false)
    {
        try { return Read(bytes, true, decode)!; }
        catch (Unstreamable) { return ParseWhole(bytes, decode); }
    }

    // the save's round trip, read the same way with each image made and dropped as it goes - xlinka
    public static void Check(byte[] bytes)
    {
        try { Read(bytes, false, false); }
        catch (Unstreamable) { using var whole = ParseWhole(bytes, false); }
    }

    private sealed class Unstreamable : Exception { }

    // reads straight out of the decompressor one layer at a time into one reused buffer. anything laid out
    // differently from what Write makes goes back to the whole document route - xlinka
    private static Parsed? Read(byte[] bytes, bool keep, bool decode)
    {
        if (!Variants.Streams) throw new Unstreamable();
        using var input = new MemoryStream(bytes, false);
        using var reader = new BinaryReader(input);
        if (reader.ReadInt32() != Magic) throw new InvalidDataException("Unknown lightmap format");
        int size = reader.ReadInt32();
        if (size <= 0 || size > LightmapAsset.MaxBytes) throw new InvalidDataException("Invalid lightmap size");
        using var zip = new BrotliStream(input, CompressionMode.Decompress);
        var doc = new VariantReader(zip, size);
        int keys = doc.Dictionary(), version = 0;
        bool? directional = null;
        bool decoded = false;
        (global::Godot.Collections.Array<Image> Images, int Count)? light = null, mask = null;
        GDict? probe = null;
        try
        {
            for (int k = 0; k < keys; k++)
            {
                switch (doc.Text())
                {
                    case "version" when k == 0:
                        version = doc.Int();
                        if (version is not (1 or 2)) throw new InvalidDataException("Unsupported lightmap version");
                        break;
                    case "directional" when version != 0 && directional == null:
                        directional = doc.Bool();
                        break;
                    case "light" when version != 0 && light == null:
                        light = ReadLayers(doc, version, keep, decode, ref decoded);
                        break;
                    case "mask" when version != 0 && mask == null:
                        bool none = false;
                        mask = ReadLayers(doc, version, keep, false, ref none);
                        break;
                    case "probes" when k == keys - 1:
                        var value = GD.BytesToVar(doc.Rest());
                        if (value.VariantType != Variant.Type.Dictionary) throw new InvalidDataException("Incomplete probe data");
                        probe = value.AsGodotDictionary();
                        break;
                    default:
                        throw new Unstreamable();
                }
            }
            if (version == 0 || directional == null || light == null || mask == null || probe == null) throw new Unstreamable();
            if (light.Value.Count == 0 || (directional.Value && light.Value.Count % 4 != 0)) throw new InvalidDataException("Invalid directional atlas layers");
            ValidateProbes(probe);
            if (!keep) return null;
            return new Parsed(directional.Value, light.Value.Images, mask.Value.Images, probe, decoded, bytes.LongLength);
        }
        catch
        {
            foreach (var image in light?.Images ?? new()) image.Dispose();
            foreach (var image in mask?.Images ?? new()) image.Dispose();
            throw;
        }
    }

    private static (global::Godot.Collections.Array<Image>, int) ReadLayers(VariantReader doc, int version, bool keep, bool decode, ref bool decoded)
    {
        int count = doc.List();
        if (count > 256) throw new InvalidDataException("Too many lightmap layers");
        var images = new global::Godot.Collections.Array<Image>();
        int width = 0, height = 0;
        string? shared = null;
        long total = 0;
        byte[]? pixels = null, texels = null;
        try
        {
            for (int i = 0; i < count; i++)
            {
                int fields = doc.Dictionary(), w = 0, h = 0;
                string? format = null;
                bool read = false;
                for (int f = 0; f < fields; f++)
                {
                    string key = doc.Text();
                    if (read) throw new Unstreamable();
                    if (key == "w") w = doc.Int();
                    else if (key == "h") h = doc.Int();
                    else if (key == "format") format = doc.Text();
                    else if (key == "pixels" && f == fields - 1)
                    {
                        string kind = version >= 2 && format != null ? format : HalfFloat;
                        var godotFormat = Format(kind);
                        int length = doc.Bytes();
                        if (w < 1 || h < 1 || w > 8192 || h > 8192 || LayerBytes(kind, w, h) != length
                            || (width != 0 && (w != width || h != height)) || (shared != null && shared != kind)
                            || (total += length) > LightmapAsset.MaxBytes)
                            throw new InvalidDataException("Invalid lightmap image");
                        width = w; height = h; shared = kind;
                        if (pixels?.Length != length) pixels = new byte[length];
                        doc.Exactly(pixels);
                        doc.Pad(length);
                        Image image;
                        if (decode && kind is BlockUnsigned or BlockSigned)
                        {
                            bool packed = kind == BlockUnsigned;
                            texels ??= new byte[(long)w * h * (packed ? 4 : 8)];
                            Bc6hDecoder.Decode(pixels, w, h, kind == BlockSigned, packed, texels);
                            image = Image.CreateFromData(w, h, false, packed ? Image.Format.Rgbe9995 : Image.Format.Rgbah, texels);
                            decoded = true;
                        }
                        else image = Image.CreateFromData(w, h, false, godotFormat, pixels);
                        if (keep) images.Add(image);
                        else image.Dispose();
                        read = true;
                    }
                    else throw new Unstreamable();
                }
                if (!read) throw new InvalidDataException("Invalid lightmap image");
            }
            return (images, count);
        }
        catch { foreach (var image in images) image.Dispose(); throw; }
    }

    private static Image.Format Format(string kind) => kind switch
    {
        HalfFloat => Image.Format.Rgbah,
        BlockUnsigned => Image.Format.BptcRgbfu,
        BlockSigned => Image.Format.BptcRgbf,
        MaskByte => Image.Format.R8,
        _ => throw new InvalidDataException("Unknown lightmap layer format"),
    };

    public static LightmapGIData Build(Parsed parsed)
    {
        var data = new LightmapGIData();
        try
        {
            data.SetUsesSphericalHarmonics(parsed.Directional);
            data.Call("_set_uses_packed_directional", true);
            data.SetLightmapTextures(Textures(parsed.Light));
            data.SetShadowmaskTextures(Textures(parsed.Mask));
            data.Call("_set_probe_data", parsed.Probe);
            return data;
        }
        catch { data.Dispose(); throw; }
    }

    private static long LayerBytes(string format, int w, int h) => format switch
    {
        HalfFloat => (long)w * h * 8,
        MaskByte => (long)w * h,
        _ => (long)((w + 3) / 4) * ((h + 3) / 4) * 16,
    };

    private static global::Godot.Collections.Array<TextureLayered> Textures(global::Godot.Collections.Array<Image> images)
    {
        var result = new global::Godot.Collections.Array<TextureLayered>();
        if (images.Count == 0) return result;
        var texture = new Texture2DArray();
        if (texture.CreateFromImages(images) != Error.Ok) { texture.Dispose(); throw new InvalidDataException("Could not upload lightmap"); }
        result.Add(texture);
        return result;
    }

    private static void ValidateProbes(GDict probe)
    {
        foreach (string key in new[] { "bounds", "points", "sh", "tetrahedra", "bsp", "interior", "baked_exposure" })
            if (!probe.ContainsKey(key)) throw new InvalidDataException("Incomplete probe data");
        var points = probe["points"].AsVector3Array();
        var sh = probe["sh"].AsColorArray();
        var tetra = probe["tetrahedra"].AsInt32Array();
        var bsp = probe["bsp"].AsInt32Array();
        var bounds = probe["bounds"].AsAabb();
        float exposure = probe["baked_exposure"].AsSingle();
        if (points.Length > 262144 || sh.Length != points.Length * 9 || tetra.Length % 4 != 0 || bsp.Length % 6 != 0
            || !bounds.Position.IsFinite() || !bounds.Size.IsFinite() || !float.IsFinite(exposure) || exposure <= 0f
            || points.Any(p => !p.IsFinite()) || sh.Any(c => !float.IsFinite(c.R) || !float.IsFinite(c.G) || !float.IsFinite(c.B))
            || tetra.Any(i => i < 0 || i >= points.Length)) throw new InvalidDataException("Invalid light probe data");
        // each BSP record ends with two children, a negative child is a tetrahedron as ~index and INT_MIN is empty
        for (int i = 0; i < bsp.Length; i += 6)
        {
            for (int j = 0; j < 4; j++)
                if (!float.IsFinite(BitConverter.Int32BitsToSingle(bsp[i + j]))) throw new InvalidDataException("Invalid probe plane");
            for (int j = 4; j < 6; j++)
            {
                int child = bsp[i + j];
                if (child == int.MinValue) continue;
                if (child >= 0 ? child <= i / 6 || child >= bsp.Length / 6 : ~child >= tetra.Length / 4)
                    throw new InvalidDataException("Invalid light probe tree");
            }
        }
    }

    // godot's own words for the containers this file nests, read once, and one small document written both ways must
    // come out byte for byte the same or the stream is never used - xlinka
    private static class Variants
    {
        public static readonly uint Dict, List, Raw, Text, Int, Long, Flag;
        public static readonly bool Streams;

        static Variants()
        {
            try
            {
                Dict = Word(GD.VarToBytes(new GDict()), 8);
                List = Word(GD.VarToBytes(new GArray()), 8);
                Raw = Word(GD.VarToBytes(Array.Empty<byte>()), 8);
                Text = Word(GD.VarToBytes(""), 8);
                Int = Word(GD.VarToBytes(1), 8);
                Long = Word(GD.VarToBytes(long.MaxValue), 12);
                Flag = Word(GD.VarToBytes(true), 8);
                var sample = new GDict
                {
                    ["version"] = 2,
                    ["directional"] = true,
                    ["light"] = new GArray { new GDict { ["w"] = 4, ["format"] = "bc6h", ["pixels"] = new byte[] { 1, 2, 3, 4, 5 } } },
                    ["probes"] = new GDict { ["sh"] = new[] { new Color(1f, 2f, 3f) }, ["bounds"] = new Aabb(Vector3.One, Vector3.One) },
                };
                using var mine = new MemoryStream();
                var doc = new VariantWriter(mine);
                doc.Dictionary(4);
                doc.Value("version"); doc.Value(2);
                doc.Value("directional"); doc.Value(true);
                doc.Value("light"); doc.List(1);
                doc.Dictionary(3);
                doc.Value("w"); doc.Value(4);
                doc.Value("format"); doc.Value("bc6h");
                doc.Value("pixels"); doc.Bytes(5); doc.Raw(new byte[] { 1, 2, 3, 4, 5 }); doc.Pad(5);
                doc.Value("probes"); doc.Value(sample["probes"]);
                Streams = mine.ToArray().AsSpan().SequenceEqual(GD.VarToBytes(sample));
            }
            catch { Streams = false; }
            if (!Streams) Lumora.Core.Logging.Logger.Warn("BakedLighting: this engine encodes variants differently, lightmaps are written and read whole");
        }

        private static uint Word(byte[] bytes, int length)
            => bytes.Length == length ? BinaryPrimitives.ReadUInt32LittleEndian(bytes) : throw new InvalidDataException("Unexpected variant encoding");
    }

    private sealed class VariantWriter(Stream to)
    {
        public long Written;

        public void Raw(ReadOnlySpan<byte> bytes)
        {
            if ((Written += bytes.Length) > LightmapAsset.MaxBytes) throw new InvalidDataException("Bake exceeds the lightmap asset limit");
            to.Write(bytes);
        }

        private void Head(uint word, int count)
        {
            Span<byte> head = stackalloc byte[8];
            BinaryPrimitives.WriteUInt32LittleEndian(head, word);
            BinaryPrimitives.WriteInt32LittleEndian(head[4..], count);
            Raw(head);
        }

        public void Value(Variant value) => Raw(GD.VarToBytes(value));
        public void Dictionary(int count) => Head(Variants.Dict, count);
        public void List(int count) => Head(Variants.List, count);
        public void Bytes(int length) => Head(Variants.Raw, length);

        public void Pad(int length)
        {
            Span<byte> zero = stackalloc byte[4];
            zero.Clear();
            Raw(zero[..((4 - length % 4) % 4)]);
        }
    }

    private sealed class VariantReader(Stream from, int size)
    {
        private long _read;
        private readonly byte[] _word = new byte[8];

        public void Exactly(Span<byte> into)
        {
            if ((_read += into.Length) > size) throw new InvalidDataException("Lightmap exceeds declared size");
            try { from.ReadExactly(into); }
            catch (EndOfStreamException) { throw new InvalidDataException("Lightmap ends early"); }
        }

        private uint Word()
        {
            Exactly(_word.AsSpan(0, 4));
            return BinaryPrimitives.ReadUInt32LittleEndian(_word);
        }

        private int Count(uint expected)
        {
            if (Word() != expected) throw new Unstreamable();
            uint count = Word();
            return count > int.MaxValue ? throw new InvalidDataException("Invalid lightmap document") : (int)count;
        }

        public int Dictionary() => Count(Variants.Dict);
        public int List() => Count(Variants.List);
        public int Bytes() => Count(Variants.Raw);

        public string Text()
        {
            int length = Count(Variants.Text);
            if (length > 1024) throw new Unstreamable();
            var text = new byte[length];
            Exactly(text);
            Pad(length);
            return System.Text.Encoding.UTF8.GetString(text);
        }

        public int Int()
        {
            uint word = Word();
            if (word == Variants.Int)
            {
                Exactly(_word.AsSpan(0, 4));
                return BinaryPrimitives.ReadInt32LittleEndian(_word);
            }
            if (word != Variants.Long) throw new Unstreamable();
            Exactly(_word.AsSpan(0, 8));
            long value = BinaryPrimitives.ReadInt64LittleEndian(_word);
            return value is < int.MinValue or > int.MaxValue ? throw new InvalidDataException("Invalid lightmap document") : (int)value;
        }

        public bool Bool()
        {
            if (Word() != Variants.Flag) throw new Unstreamable();
            return Word() != 0;
        }

        public void Pad(int length)
        {
            int pad = (4 - length % 4) % 4;
            if (pad > 0) Exactly(_word.AsSpan(0, pad));
        }

        // what is left of the declared size, the probe dictionary always comes last - xlinka
        public byte[] Rest()
        {
            var rest = new byte[size - _read];
            Exactly(rest);
            if (from.ReadByte() != -1) throw new InvalidDataException("Lightmap exceeds declared size");
            return rest;
        }
    }

    // the compressed file gathers in small pieces and is joined once, no doubling buffer, nothing on the large object heap - xlinka
    private sealed class Pieces : Stream
    {
        private const int Size = 64 * 1024;
        private readonly List<byte[]> _pieces = new();
        private int _used = Size;
        private long _length;

        public override void Write(ReadOnlySpan<byte> buffer)
        {
            while (buffer.Length > 0)
            {
                if (_used == Size) { _pieces.Add(new byte[Size]); _used = 0; }
                int n = System.Math.Min(buffer.Length, Size - _used);
                buffer[..n].CopyTo(_pieces[^1].AsSpan(_used));
                _used += n;
                _length += n;
                buffer = buffer[n..];
            }
        }

        public override void Write(byte[] buffer, int offset, int count) => Write(buffer.AsSpan(offset, count));

        public void Patch(int offset, int value) => BinaryPrimitives.WriteInt32LittleEndian(_pieces[0].AsSpan(offset), value);

        public byte[] Join()
        {
            var all = new byte[_length];
            int at = 0;
            foreach (var piece in _pieces)
            {
                int n = (int)System.Math.Min(Size, _length - at);
                piece.AsSpan(0, n).CopyTo(all.AsSpan(at));
                at += n;
            }
            _pieces.Clear();
            return all;
        }

        public override bool CanRead => false;
        public override bool CanSeek => false;
        public override bool CanWrite => true;
        public override long Length => _length;
        public override long Position { get => _length; set => throw new NotSupportedException(); }
        public override void Flush() { }
        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
    }

    // the old whole document route, only for an engine whose variant encoding the stream does not match - xlinka
    private static byte[] WriteWhole(LightmapGIData data, bool compress, out bool compressed, out long stored,
        Action<int, int>? progress, Func<bool>? stop, Action<int, Image>? seen)
    {
        var light = compress ? WholeLayers(data.GetLightmapTextures(), true, progress, stop, seen) : null;
        compressed = light != null;
        var doc = new GDict
        {
            ["version"] = compressed ? 2 : 1,
            ["directional"] = data.IsUsingSphericalHarmonics(),
            ["light"] = light ?? WholeLayers(data.GetLightmapTextures(), false, progress, stop, seen)!,
            ["mask"] = WholeMasks(data.GetShadowmaskTextures(), stop),
            ["probes"] = data.Call("_get_probe_data")
        };
        byte[] raw = GD.VarToBytes(doc);
        stored = raw.LongLength;
        if (raw.Length > LightmapAsset.MaxBytes) throw new InvalidDataException("Bake exceeds the lightmap asset limit");
        using var output = new MemoryStream();
        using (var writer = new BinaryWriter(output, System.Text.Encoding.UTF8, true))
        { writer.Write(Magic); writer.Write(raw.Length); }
        using (var zip = new BrotliStream(output, CompressionLevel.Fastest, true)) zip.Write(raw);
        return output.ToArray();
    }

    private static GArray WholeMasks(global::Godot.Collections.Array<TextureLayered> textures, Func<bool>? stop)
    {
        var result = new GArray();
        foreach (var texture in textures)
            for (int i = 0; i < texture.GetLayers(); i++)
            {
                if (stop?.Invoke() == true) throw new OperationCanceledException();
                using var image = MaskImage(texture, i);
                result.Add(new GDict { ["w"] = image.GetWidth(), ["h"] = image.GetHeight(), ["format"] = MaskByte, ["pixels"] = image.GetData() });
            }
        return result;
    }

    private static GArray? WholeLayers(global::Godot.Collections.Array<TextureLayered> textures, bool compress, Action<int, int>? progress,
        Func<bool>? stop, Action<int, Image>? seen)
    {
        var result = new GArray();
        int total = textures.Sum(t => t.GetLayers()), done = 0;
        foreach (var texture in textures)
            for (int i = 0; i < texture.GetLayers(); i++)
            {
                if (stop?.Invoke() == true) throw new OperationCanceledException();
                using var image = texture.GetLayerData(i);
                if (image.IsCompressed() && image.Decompress() != Error.Ok) throw new InvalidDataException("Compressed atlas could not be read");
                image.ClearMipmaps();
                seen?.Invoke(done, image);
                if (compress)
                {
                    image.Convert(Image.Format.Rgbh);
                    using var into = new MemoryStream();
                    byte[]? strip = null;
                    if (image.GetWidth() % 4 != 0 || image.GetHeight() % 4 != 0 || !Blocks(image, new VariantWriter(into), stop, ref strip)) return null;
                    result.Add(new GDict { ["w"] = image.GetWidth(), ["h"] = image.GetHeight(), ["format"] = BlockUnsigned, ["pixels"] = into.ToArray() });
                }
                else
                {
                    image.Convert(Image.Format.Rgbah);
                    result.Add(new GDict { ["w"] = image.GetWidth(), ["h"] = image.GetHeight(), ["format"] = HalfFloat, ["pixels"] = image.GetData() });
                }
                progress?.Invoke(++done, total);
            }
        return result;
    }

    private static Parsed ParseWhole(byte[] bytes, bool decode)
    {
        using var input = new MemoryStream(bytes, false);
        using var reader = new BinaryReader(input);
        if (reader.ReadInt32() != Magic) throw new InvalidDataException("Unknown lightmap format");
        int size = reader.ReadInt32();
        if (size <= 0 || size > LightmapAsset.MaxBytes) throw new InvalidDataException("Invalid lightmap size");
        byte[] raw = new byte[size];
        using (var zip = new BrotliStream(input, CompressionMode.Decompress))
        { zip.ReadExactly(raw); if (zip.ReadByte() != -1) throw new InvalidDataException("Lightmap exceeds declared size"); }
        var value = GD.BytesToVar(raw);
        if (value.VariantType != Variant.Type.Dictionary) throw new InvalidDataException("Invalid lightmap document");
        var doc = value.AsGodotDictionary();
        int version = doc.ContainsKey("version") ? doc["version"].AsInt32() : 0;
        if (version is not (1 or 2)) throw new InvalidDataException("Unsupported lightmap version");
        var light = doc["light"].AsGodotArray();
        bool directional = doc["directional"].AsBool();
        if (light.Count == 0 || (directional && light.Count % 4 != 0)) throw new InvalidDataException("Invalid directional atlas layers");
        var probe = doc["probes"].AsGodotDictionary();
        ValidateProbes(probe);
        bool decoded = false, none = false;
        var lightImages = WholeImages(light, version, decode, ref decoded);
        try { return new Parsed(directional, lightImages, WholeImages(doc["mask"].AsGodotArray(), version, false, ref none), probe, decoded, bytes.LongLength); }
        catch { foreach (var image in lightImages) image.Dispose(); throw; }
    }

    private static global::Godot.Collections.Array<Image> WholeImages(GArray layers, int version, bool decode, ref bool decoded)
    {
        var images = new global::Godot.Collections.Array<Image>();
        if (layers.Count > 256) throw new InvalidDataException("Too many lightmap layers");
        int width = 0, height = 0;
        string? shared = null;
        long total = 0;
        try
        {
            foreach (var item in layers)
            {
                var entry = item.AsGodotDictionary();
                int w = entry["w"].AsInt32(), h = entry["h"].AsInt32();
                string format = version >= 2 && entry.ContainsKey("format") ? entry["format"].AsString() : HalfFloat;
                byte[] pixels = entry["pixels"].AsByteArray();
                var godotFormat = Format(format);
                if (w < 1 || h < 1 || w > 8192 || h > 8192 || LayerBytes(format, w, h) != pixels.Length
                    || (width != 0 && (w != width || h != height)) || (shared != null && shared != format)
                    || (total += pixels.Length) > LightmapAsset.MaxBytes)
                    throw new InvalidDataException("Invalid lightmap image");
                width = w; height = h; shared = format;
                if (decode && format is BlockUnsigned or BlockSigned)
                {
                    bool packed = format == BlockUnsigned;
                    var texels = new byte[(long)w * h * (packed ? 4 : 8)];
                    Bc6hDecoder.Decode(pixels, w, h, format == BlockSigned, packed, texels);
                    images.Add(Image.CreateFromData(w, h, false, packed ? Image.Format.Rgbe9995 : Image.Format.Rgbah, texels));
                    decoded = true;
                }
                else images.Add(Image.CreateFromData(w, h, false, godotFormat, pixels));
            }
            return images;
        }
        catch { foreach (var image in images) image.Dispose(); throw; }
    }
}
