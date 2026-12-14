// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Text;
using System.Threading.Tasks;

namespace Lumora.Core.Assets;

internal sealed class ExrChannel
{
    public const int UInt = 0;
    public const int Half = 1;
    public const int Float = 2;

    public string Name = "";
    public int Type;
    public bool Linear;
    public int XSampling = 1;
    public int YSampling = 1;

    public int Bytes => Type == Half ? 2 : 4;
}

internal readonly record struct ExrBox(int MinX, int MinY, int MaxX, int MaxY)
{
    public int Width => MaxX - MinX + 1;
    public int Height => MaxY - MinY + 1;

    public static int Mod(int x, int y)
    {
        int m = x % y;
        return m < 0 ? m + y : m;
    }

    private static int FloorDiv(int x, int y) => x >= 0 ? x / y : -((-x + y - 1) / y);

    // how many of a..b a channel sampled every s holds
    public static int Samples(int s, int a, int b) => FloorDiv(b, s) - FloorDiv(a - 1, s);
}

// OpenEXR pictures, single part, scanline or tiled but only level 0 of a mip chain, every compression the format names
// rows come out top down as RGBA half floats and a broken file throws InvalidDataException with a short reason - xlinka
public static class ExrDecoder
{
    private const int TiledFlag = 0x200;
    private const int DeepFlag = 0x800;
    private const int MultiPartFlag = 0x1000;

    private static readonly string[] CompressionNames = { "none", "RLE", "ZIPS", "ZIP", "PIZ", "PXR24", "B44", "B44A", "DWAA", "DWAB" };

    private sealed class Header
    {
        public readonly List<ExrChannel> Channels = new();
        public int Compression;
        public ExrBox Data;
        public bool Tiled;
        public int TileWidth;
        public int TileHeight;
        public int TableAt;
        public int[] Slots = Array.Empty<int>();
    }

    public static bool IsExr(ReadOnlySpan<byte> data) => data.Length >= 4 && data[0] == 0x76 && data[1] == 0x2F && data[2] == 0x31 && data[3] == 0x01;

    public static byte[] DecodeHalf(byte[] data, out int width, out int height)
    {
        var header = ReadHeader(data);
        width = header.Data.Width;
        height = header.Data.Height;
        if ((long)width * height * 8 > int.MaxValue)
            throw new InvalidDataException($"EXR picture {width}x{height} is too big to hold whole");
        var output = new byte[(long)width * height * 8];
        int w = width;
        var chunks = ChunkList(data, header);
        try
        {
            Parallel.For(0, chunks.Count, i =>
            {
                var (range, raw) = ReadChunk(data, header, chunks[i], i);
                WriteRows(raw, range, header, output, w);
            });
        }
        catch (AggregateException ex) when (ex.InnerException != null)
        {
            throw ex.InnerException is InvalidDataException bad ? bad : new InvalidDataException(ex.InnerException.Message, ex.InnerException);
        }
        return output;
    }

    // box-averaged straight into the target size a block at a time, so a huge picture never sits whole in memory
    // scanline files only, tiled ones return null for the caller to decode whole
    public static byte[]? DecodeReducedHalf(byte[] data, int targetWidth, int targetHeight)
    {
        var header = ReadHeader(data);
        if (header.Tiled)
            return null;
        int w = header.Data.Width, h = header.Data.Height;
        var reducer = new RowReducer(w, h, targetWidth, targetHeight);
        var chunks = ChunkList(data, header);
        var row = new float[w * 4];
        for (int i = 0; i < chunks.Count; i++)
        {
            var (range, raw) = ReadChunk(data, header, chunks[i], i);
            ConvertRows(raw, range, header, row, (y, values) => reducer.Add(y - header.Data.MinY, values));
        }
        return reducer.Finish();
    }

    private static Header ReadHeader(byte[] d)
    {
        if (!IsExr(d) || d.Length < 8)
            throw new InvalidDataException("not an EXR file");
        int version = BinaryPrimitives.ReadInt32LittleEndian(d.AsSpan(4));
        if ((version & 0xff) != 2)
            throw new InvalidDataException($"EXR version {version & 0xff} is not read here");
        if ((version & MultiPartFlag) != 0)
            throw new InvalidDataException("multi-part EXR is not read here");
        if ((version & DeepFlag) != 0)
            throw new InvalidDataException("deep EXR is not read here");

        var header = new Header { Tiled = (version & TiledFlag) != 0, Compression = -1 };
        bool hasWindow = false;
        int levelMode = 0;
        int at = 8;
        while (true)
        {
            if (at >= d.Length)
                throw new InvalidDataException("EXR header is cut short");
            if (d[at] == 0)
            {
                at++;
                break;
            }
            string name = Text(d, ref at);
            string type = Text(d, ref at);
            if (at + 4 > d.Length)
                throw new InvalidDataException("EXR header is cut short");
            int size = BinaryPrimitives.ReadInt32LittleEndian(d.AsSpan(at));
            at += 4;
            if (size < 0 || at + size > d.Length)
                throw new InvalidDataException($"EXR attribute {name} runs past the file");
            var value = d.AsSpan(at, size);
            at += size;
            switch (name)
            {
                case "channels" when type == "chlist":
                    ReadChannels(value, header.Channels);
                    break;
                case "compression" when size >= 1:
                    header.Compression = value[0];
                    break;
                case "dataWindow" when size >= 16:
                    header.Data = new ExrBox(BinaryPrimitives.ReadInt32LittleEndian(value), BinaryPrimitives.ReadInt32LittleEndian(value.Slice(4)),
                        BinaryPrimitives.ReadInt32LittleEndian(value.Slice(8)), BinaryPrimitives.ReadInt32LittleEndian(value.Slice(12)));
                    hasWindow = true;
                    break;
                case "tiles" when size >= 9:
                    header.TileWidth = (int)BinaryPrimitives.ReadUInt32LittleEndian(value);
                    header.TileHeight = (int)BinaryPrimitives.ReadUInt32LittleEndian(value.Slice(4));
                    levelMode = value[8] & 0x0f;
                    break;
            }
        }

        if (!hasWindow || header.Data.Width <= 0 || header.Data.Height <= 0 || header.Data.Width > 65536 || header.Data.Height > 65536)
            throw new InvalidDataException("EXR data window is missing or out of range");
        if (header.Channels.Count == 0)
            throw new InvalidDataException("EXR has no channels");
        if (header.Compression < 0 || header.Compression >= CompressionNames.Length)
            throw new InvalidDataException($"EXR compression {header.Compression} is not one the format names");
        if (header.Tiled && (header.TileWidth <= 0 || header.TileHeight <= 0 || levelMode > 2))
            throw new InvalidDataException("EXR tile description is out of range");
        foreach (var channel in header.Channels)
        {
            if (channel.Type is < 0 or > 2 || channel.XSampling < 1 || channel.YSampling < 1)
                throw new InvalidDataException($"EXR channel {channel.Name} is out of range");
        }
        header.TableAt = at;
        header.Slots = PickSlots(header.Channels);
        return header;
    }

    private static string Text(byte[] d, ref int at)
    {
        int zero = Array.IndexOf(d, (byte)0, at);
        if (zero < 0)
            throw new InvalidDataException("EXR header is cut short");
        string text = Encoding.UTF8.GetString(d, at, zero - at);
        at = zero + 1;
        return text;
    }

    // stored sorted by name, the order every block lays its channels out in
    private static void ReadChannels(ReadOnlySpan<byte> v, List<ExrChannel> channels)
    {
        int at = 0;
        while (at < v.Length && v[at] != 0)
        {
            int zero = v.Slice(at).IndexOf((byte)0);
            if (zero < 0 || at + zero + 17 > v.Length)
                throw new InvalidDataException("EXR channel list is cut short");
            string name = Encoding.UTF8.GetString(v.Slice(at, zero));
            at += zero + 1;
            channels.Add(new ExrChannel
            {
                Name = name,
                Type = BinaryPrimitives.ReadInt32LittleEndian(v.Slice(at)),
                Linear = v[at + 4] != 0,
                XSampling = BinaryPrimitives.ReadInt32LittleEndian(v.Slice(at + 8)),
                YSampling = BinaryPrimitives.ReadInt32LittleEndian(v.Slice(at + 12)),
            });
            at += 16;
        }
    }

    // 0 to 3 for red, green, blue, alpha, 4 for a grey channel copied to all three, -1 left out
    // the unnamed layer first, else the first layer holding colour, a combined pass before the rest
    private static int[] PickSlots(List<ExrChannel> channels)
    {
        static (string Layer, string Name) Split(string name)
        {
            int dot = name.LastIndexOf('.');
            return dot < 0 ? ("", name) : (name.Substring(0, dot), name.Substring(dot + 1));
        }

        static int Slot(string name) => name.ToLowerInvariant() switch
        {
            "r" or "red" => 0,
            "g" or "green" => 1,
            "b" or "blue" => 2,
            "a" or "alpha" => 3,
            "y" or "l" or "luminance" => 4,
            _ => -1,
        };

        var layers = new SortedDictionary<string, List<int>>(StringComparer.Ordinal);
        for (int i = 0; i < channels.Count; i++)
        {
            var (layer, name) = Split(channels[i].Name);
            if (Slot(name) < 0)
                continue;
            if (!layers.TryGetValue(layer, out var list))
                layers[layer] = list = new List<int>();
            list.Add(i);
        }

        string? chosen = null;
        if (layers.ContainsKey(""))
            chosen = "";
        else
        {
            foreach (var layer in layers.Keys)
            {
                if (layer.EndsWith("combined", StringComparison.OrdinalIgnoreCase))
                {
                    chosen = layer;
                    break;
                }
            }
            chosen ??= layers.Count > 0 ? First(layers.Keys) : null;
        }

        var slots = new int[channels.Count];
        Array.Fill(slots, -1);
        if (chosen == null)
        {
            slots[0] = 4;
            return slots;
        }

        bool colour = false;
        foreach (int i in layers[chosen])
            colour |= Slot(Split(channels[i].Name).Name) is >= 0 and <= 2;
        foreach (int i in layers[chosen])
        {
            int slot = Slot(Split(channels[i].Name).Name);
            if (slot == 4 && colour)
                continue;
            slots[i] = slot;
        }
        return slots;
    }

    private static string First(IEnumerable<string> keys)
    {
        foreach (var key in keys)
            return key;
        return "";
    }

    private static int LinesPerChunk(int compression) => compression switch
    {
        0 or 1 or 2 => 1,
        3 or 5 => 16,
        4 or 6 or 7 or 8 => 32,
        _ => 256,
    };

    private readonly record struct Chunk(long At, ExrBox Range);

    private static List<Chunk> ChunkList(byte[] d, Header header)
    {
        var data = header.Data;
        var list = new List<Chunk>();
        if (!header.Tiled)
        {
            int lines = LinesPerChunk(header.Compression);
            int count = (data.Height + lines - 1) / lines;
            for (int i = 0; i < count; i++)
            {
                int y0 = data.MinY + i * lines;
                list.Add(new Chunk(Offset(d, header, i), new ExrBox(data.MinX, y0, data.MaxX, System.Math.Min(y0 + lines - 1, data.MaxY))));
            }
            return list;
        }
        int tilesX = (data.Width + header.TileWidth - 1) / header.TileWidth;
        int tilesY = (data.Height + header.TileHeight - 1) / header.TileHeight;
        for (int ty = 0; ty < tilesY; ty++)
        {
            for (int tx = 0; tx < tilesX; tx++)
            {
                int x0 = data.MinX + tx * header.TileWidth;
                int y0 = data.MinY + ty * header.TileHeight;
                list.Add(new Chunk(Offset(d, header, ty * tilesX + tx),
                    new ExrBox(x0, y0, System.Math.Min(x0 + header.TileWidth - 1, data.MaxX), System.Math.Min(y0 + header.TileHeight - 1, data.MaxY))));
            }
        }
        return list;
    }

    private static long Offset(byte[] d, Header header, int index)
    {
        long at = header.TableAt + (long)index * 8;
        if (at + 8 > d.Length)
            throw new InvalidDataException("EXR chunk table is cut short");
        long offset = (long)BinaryPrimitives.ReadUInt64LittleEndian(d.AsSpan((int)at));
        if (offset <= 0 || offset >= d.Length)
            throw new InvalidDataException("EXR chunk table points outside the file");
        return offset;
    }

    private static int RawSize(ExrBox range, List<ExrChannel> channels)
    {
        long size = 0;
        for (int y = range.MinY; y <= range.MaxY; y++)
        {
            foreach (var channel in channels)
            {
                if (ExrBox.Mod(y, channel.YSampling) == 0)
                    size += (long)ExrBox.Samples(channel.XSampling, range.MinX, range.MaxX) * channel.Bytes;
            }
        }
        if (size > int.MaxValue)
            throw new InvalidDataException("EXR chunk is too big");
        return (int)size;
    }

    private static (ExrBox Range, byte[] Raw) ReadChunk(byte[] d, Header header, Chunk chunk, int index)
    {
        int at = (int)chunk.At;
        int headerBytes = header.Tiled ? 20 : 8;
        if (at + headerBytes > d.Length)
            throw new InvalidDataException("EXR chunk is cut short");
        if (header.Tiled)
        {
            int levelX = BinaryPrimitives.ReadInt32LittleEndian(d.AsSpan(at + 8));
            int levelY = BinaryPrimitives.ReadInt32LittleEndian(d.AsSpan(at + 12));
            if (levelX != 0 || levelY != 0)
                throw new InvalidDataException("EXR tile table points at the wrong level");
        }
        else if (BinaryPrimitives.ReadInt32LittleEndian(d.AsSpan(at)) != chunk.Range.MinY)
        {
            throw new InvalidDataException($"EXR chunk {index} is out of place");
        }
        int size = BinaryPrimitives.ReadInt32LittleEndian(d.AsSpan(at + headerBytes - 4));
        at += headerBytes;
        if (size < 0 || at + (long)size > d.Length)
            throw new InvalidDataException($"EXR chunk {index} runs past the file");

        int rawSize = RawSize(chunk.Range, header.Channels);
        byte[] raw;
        if (header.Compression == 0 || size >= rawSize)
        {
            if (size < rawSize)
                throw new InvalidDataException($"EXR chunk {index} is cut short");
            raw = new byte[rawSize];
            Buffer.BlockCopy(d, at, raw, 0, rawSize);
            return (chunk.Range, raw);
        }

        switch (header.Compression)
        {
            case 1:
                raw = new byte[rawSize];
                if (Unrun(d.AsSpan(at, size), raw) != rawSize)
                    throw new InvalidDataException($"EXR chunk {index} runs do not fill it");
                Unpredict(raw);
                raw = Uninterleave(raw);
                break;
            case 2:
            case 3:
                raw = Inflate(d, at, size, rawSize);
                Unpredict(raw);
                raw = Uninterleave(raw);
                break;
            case 4:
                raw = ExrPiz.Decode(d.AsSpan(at, size), rawSize, chunk.Range, header.Channels);
                break;
            case 5:
                raw = ExrBlocks.DecodePxr24(d, at, size, rawSize, chunk.Range, header.Channels);
                break;
            case 6:
            case 7:
                raw = ExrBlocks.DecodeB44(d.AsSpan(at, size), rawSize, chunk.Range, header.Channels);
                break;
            default:
                raw = ExrDwa.Decode(d, at, size, rawSize, chunk.Range, header.Channels);
                break;
        }
        if (raw.Length != rawSize)
            throw new InvalidDataException($"EXR chunk {index} unpacked to the wrong size");
        return (chunk.Range, raw);
    }

    private static void WriteRows(byte[] raw, ExrBox range, Header header, byte[] output, int width)
    {
        var row = new float[range.Width * 4];
        var origin = header.Data;
        ConvertRows(raw, range, header, row, (y, values) =>
        {
            int at = ((y - origin.MinY) * width + (range.MinX - origin.MinX)) * 8;
            var target = output.AsSpan(at, values.Length * 2);
            for (int i = 0; i < values.Length; i++)
                BinaryPrimitives.WriteUInt16LittleEndian(target.Slice(i * 2), HalfBits(values[i]));
        });
    }

    internal static ushort HalfBits(float v) => BitConverter.HalfToUInt16Bits((Half)InRange(v));

    // what a half can hold, so a reduced picture averages the same values a whole one keeps
    internal static float InRange(float v) => float.IsNaN(v) ? 0f : System.Math.Clamp(v, -65504f, 65504f);

    // a channel sampled every few rows keeps its last value in between, every few columns repeats sideways
    private static void ConvertRows(byte[] raw, ExrBox range, Header header, float[] row, Action<int, float[]> sink)
    {
        int width = range.Width;
        for (int i = 0; i < width; i++)
        {
            row[i * 4] = 0f;
            row[i * 4 + 1] = 0f;
            row[i * 4 + 2] = 0f;
            row[i * 4 + 3] = 1f;
        }
        var channels = header.Channels;
        var slots = header.Slots;
        int o = 0;
        for (int y = range.MinY; y <= range.MaxY; y++)
        {
            for (int c = 0; c < channels.Count; c++)
            {
                var channel = channels[c];
                if (ExrBox.Mod(y, channel.YSampling) != 0)
                    continue;
                int n = ExrBox.Samples(channel.XSampling, range.MinX, range.MaxX);
                int slot = slots[c];
                if (slot < 0)
                {
                    o += n * channel.Bytes;
                    continue;
                }
                int step = channel.XSampling;
                int first = ExrBox.Mod(-range.MinX, step);
                for (int i = 0; i < n; i++)
                {
                    float v = channel.Type switch
                    {
                        ExrChannel.Half => (float)BinaryPrimitives.ReadHalfLittleEndian(raw.AsSpan(o)),
                        ExrChannel.Float => BinaryPrimitives.ReadSingleLittleEndian(raw.AsSpan(o)),
                        _ => BinaryPrimitives.ReadUInt32LittleEndian(raw.AsSpan(o)),
                    };
                    o += channel.Bytes;
                    int x = first + i * step;
                    for (int k = 0; k < step && x + k < width; k++)
                    {
                        int px = (x + k) * 4;
                        if (slot == 4)
                        {
                            row[px] = v;
                            row[px + 1] = v;
                            row[px + 2] = v;
                        }
                        else
                        {
                            row[px + slot] = v;
                        }
                    }
                }
            }
            sink(y, row);
        }
    }

    internal static byte[] Inflate(byte[] source, int offset, int length, int expected)
    {
        var output = new byte[expected];
        try
        {
            using var stream = new ZLibStream(new MemoryStream(source, offset, length, writable: false), CompressionMode.Decompress);
            int read = 0;
            while (read < expected)
            {
                int n = stream.Read(output, read, expected - read);
                if (n <= 0)
                    break;
                read += n;
            }
            if (read != expected)
                throw new InvalidDataException("deflated data is shorter than expected");
        }
        catch (InvalidDataException)
        {
            throw;
        }
        catch (Exception ex) when (ex is IOException or ArgumentException)
        {
            throw new InvalidDataException("deflated data is broken", ex);
        }
        return output;
    }

    // undoes the byte delta the writer runs before packing
    internal static void Unpredict(Span<byte> t)
    {
        for (int i = 1; i < t.Length; i++)
            t[i] = (byte)(t[i - 1] + t[i] - 128);
    }

    // the writer splits even and odd bytes into two halves, this zips them back
    internal static byte[] Uninterleave(byte[] t)
    {
        var output = new byte[t.Length];
        int half = (t.Length + 1) / 2;
        int a = 0, b = half;
        for (int i = 0; i < t.Length; i++)
            output[i] = (i & 1) == 0 ? t[a++] : t[b++];
        return output;
    }

    // signed count bytes, negative copies that many literals, positive repeats the next byte count + 1 times
    internal static int Unrun(ReadOnlySpan<byte> input, Span<byte> output)
    {
        int at = 0;
        int written = 0;
        while (at < input.Length)
        {
            int count = (sbyte)input[at++];
            if (count < 0)
            {
                count = -count;
                if (written + count > output.Length || at + count > input.Length)
                    return -1;
                input.Slice(at, count).CopyTo(output.Slice(written));
                written += count;
                at += count;
            }
            else
            {
                if (written + count + 1 > output.Length || at >= input.Length)
                    return -1;
                output.Slice(written, count + 1).Fill(input[at++]);
                written += count + 1;
            }
        }
        return written;
    }

    // box filter straight from source rows to target rows, rows arrive top to bottom
    private sealed class RowReducer
    {
        private readonly int _width;
        private readonly int _height;
        private readonly int _targetWidth;
        private readonly int _targetHeight;
        private readonly int[] _columnOf;
        private readonly int[] _columnCount;
        private readonly int[] _rowCount;
        private readonly double[] _sums;
        private readonly byte[] _result;
        private int _openRow = -1;

        public RowReducer(int width, int height, int targetWidth, int targetHeight)
        {
            _width = width;
            _height = height;
            _targetWidth = targetWidth;
            _targetHeight = targetHeight;
            _columnOf = new int[width];
            _columnCount = new int[targetWidth];
            for (int x = 0; x < width; x++)
            {
                _columnOf[x] = (int)((long)x * targetWidth / width);
                _columnCount[_columnOf[x]]++;
            }
            _rowCount = new int[targetHeight];
            for (int y = 0; y < height; y++)
                _rowCount[(int)((long)y * targetHeight / height)]++;
            _sums = new double[targetWidth * 4];
            _result = new byte[(long)targetWidth * targetHeight * 8];
        }

        public void Add(int y, float[] values)
        {
            int target = (int)((long)y * _targetHeight / _height);
            if (target != _openRow)
            {
                if (_openRow >= 0)
                    Flush();
                _openRow = target;
            }
            for (int x = 0; x < _width; x++)
            {
                int o = _columnOf[x] * 4;
                _sums[o] += InRange(values[x * 4]);
                _sums[o + 1] += InRange(values[x * 4 + 1]);
                _sums[o + 2] += InRange(values[x * 4 + 2]);
                _sums[o + 3] += InRange(values[x * 4 + 3]);
            }
        }

        private void Flush()
        {
            long at = (long)_openRow * _targetWidth * 8;
            for (int x = 0; x < _targetWidth; x++)
            {
                double n = System.Math.Max(1, _columnCount[x]) * (double)System.Math.Max(1, _rowCount[_openRow]);
                for (int c = 0; c < 4; c++, at += 2)
                    BinaryPrimitives.WriteUInt16LittleEndian(_result.AsSpan((int)at), HalfBits((float)(_sums[x * 4 + c] / n)));
            }
            Array.Clear(_sums);
        }

        public byte[] Finish()
        {
            if (_openRow >= 0)
                Flush();
            _openRow = -1;
            return _result;
        }
    }
}
