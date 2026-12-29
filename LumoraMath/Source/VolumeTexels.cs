// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Buffers.Binary;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace Lumora.Core.Math;

public enum VolumeTexelFormat
{
    // 4 bytes a texel, 0..1
    Rgba8,

    // 4 half floats a texel, keeps values past 1 and below 0
    RgbaHalf,
}

public enum VolumeFilter
{
    Trilinear,

    Nearest,
}

public enum VolumeWrap
{
    Repeat,

    Clamp,

    Mirror,

    // mirrored once below zero, clamped past that
    MirrorOnce,

    // transparent black past an edge
    Border,
}

// a 3D grid of texels, x across a slice, y down it with row 0 at the top (v 0), z from slice to slice (w 0 is slice
// 0), one array a mip level, levels halving to 1x1x1 the way the graphics card wants a 3D textures chain. never
// changed once built so a particle step on any thread samples it while its owner swaps in another. texel centres sit
// at half steps like the card samples it -xlinka
public sealed class VolumeTexels
{
    // MaxEdge per axis, MaxTexels in all. 256^3 is 64 MB as bytes, 128 MB as halves
    public const int MaxEdge = 2048;
    public const long MaxTexels = 1L << 25;

    private const float Inverse = 1f / 255f;

    public readonly int Width;
    public readonly int Height;
    public readonly int Depth;
    public readonly VolumeTexelFormat Format;

    private readonly byte[][] _levels;

    private VolumeTexels(int width, int height, int depth, VolumeTexelFormat format, byte[][] levels)
    {
        Width = width;
        Height = height;
        Depth = depth;
        Format = format;
        _levels = levels;
    }

    // level0 is width * height * depth texels in the layout above, kept, not copied
    public static VolumeTexels Create(int width, int height, int depth, VolumeTexelFormat format, byte[] level0)
    {
        if (!Fits(width, height, depth))
            throw new ArgumentOutOfRangeException(nameof(width), $"a volume of {width}x{height}x{depth} is outside 1..{MaxEdge} a side or {MaxTexels} texels");
        long bytes = (long)width * height * depth * BytesPer(format);
        if (level0 == null || level0.LongLength != bytes)
            throw new ArgumentException($"{width}x{height}x{depth} {format} takes {bytes} bytes, got {level0?.LongLength ?? 0}", nameof(level0));
        return new VolumeTexels(width, height, depth, format, new[] { level0 });
    }

    public static bool Fits(int width, int height, int depth)
        => width >= 1 && height >= 1 && depth >= 1 && width <= MaxEdge && height <= MaxEdge && depth <= MaxEdge
            && (long)width * height * depth <= MaxTexels;

    public static int BytesPer(VolumeTexelFormat format) => format == VolumeTexelFormat.RgbaHalf ? 8 : 4;

    public int BytesPerTexel => BytesPer(Format);

    public int Levels => _levels.Length;

    public bool HasMips => _levels.Length > 1;

    public long ByteSize
    {
        get
        {
            long total = 0;
            foreach (var level in _levels)
                total += level.LongLength;
            return total;
        }
    }

    public int3 Size => new int3(Width, Height, Depth);

    public int3 LevelSize(int mip)
        => new int3(System.Math.Max(1, Width >> mip), System.Math.Max(1, Height >> mip), System.Math.Max(1, Depth >> mip));

    public ReadOnlySpan<byte> LevelBytes(int mip) => _levels[mip];

    public ReadOnlySpan<byte> SliceBytes(int mip, int z)
    {
        var size = LevelSize(mip);
        int plane = size.x * size.y * BytesPerTexel;
        return _levels[mip].AsSpan(z * plane, plane);
    }

    // halving down to 1x1x1
    public static int LevelCount(int width, int height, int depth)
    {
        int count = 1;
        while (width > 1 || height > 1 || depth > 1)
        {
            width = System.Math.Max(1, width >> 1);
            height = System.Math.Max(1, height >> 1);
            depth = System.Math.Max(1, depth >> 1);
            count++;
        }
        return count;
    }

    // TEXELS

    public bool Contains(int x, int y, int z, int mip = 0)
    {
        if (mip < 0 || mip >= _levels.Length)
            return false;
        var size = LevelSize(mip);
        return x >= 0 && y >= 0 && z >= 0 && x < size.x && y < size.y && z < size.z;
    }

    // inside only, check Contains first
    public colorHDR Texel(int x, int y, int z, int mip = 0)
    {
        var size = LevelSize(mip);
        int index = (z * size.y + y) * size.x + x;
        return Format == VolumeTexelFormat.Rgba8 ? Bytes.Read(_levels[mip], index) : Halves.Read(_levels[mip], index);
    }

    // bytes round and clamp to 0..1, halves keep the value
    public static void Write(Span<byte> level, VolumeTexelFormat format, int index, in colorHDR value)
    {
        if (format == VolumeTexelFormat.Rgba8)
        {
            int at = index * 4;
            level[at] = ToByte(value.r);
            level[at + 1] = ToByte(value.g);
            level[at + 2] = ToByte(value.b);
            level[at + 3] = ToByte(value.a);
            return;
        }
        int h = index * 8;
        BinaryPrimitives.WriteHalfLittleEndian(level.Slice(h), (Half)value.r);
        BinaryPrimitives.WriteHalfLittleEndian(level.Slice(h + 2), (Half)value.g);
        BinaryPrimitives.WriteHalfLittleEndian(level.Slice(h + 4), (Half)value.b);
        BinaryPrimitives.WriteHalfLittleEndian(level.Slice(h + 6), (Half)value.a);
    }

    public static byte ToByte(float value)
    {
        if (!(value > 0f))
            return 0;
        if (value >= 1f)
            return 255;
        return (byte)(value * 255f + 0.5f);
    }

    // SAMPLING

    public colorHDR Sample(in float3 uvw, VolumeFilter filter = VolumeFilter.Trilinear, VolumeWrap wrap = VolumeWrap.Clamp, int mip = 0)
    {
        if (mip < 0)
            mip = 0;
        else if (mip >= _levels.Length)
            mip = _levels.Length - 1;
        var size = mip == 0 ? new int3(Width, Height, Depth) : LevelSize(mip);
        var data = _levels[mip];
        bool bytes = Format == VolumeTexelFormat.Rgba8;
        if (filter == VolumeFilter.Nearest)
            return bytes ? Nearest<Bytes>(data, size, uvw, wrap) : Nearest<Halves>(data, size, uvw, wrap);
        if (wrap == VolumeWrap.Border)
            return bytes ? TrilinearBorder<Bytes>(data, size, uvw) : TrilinearBorder<Halves>(data, size, uvw);
        return bytes ? Trilinear<Bytes>(data, size, uvw, wrap) : Trilinear<Halves>(data, size, uvw, wrap);
    }

    // same arithmetic as the slice sheet sampler step for step so a sheet cut into this grid samples to the same
    // bits. each slice blended in x then y, then the two slices -xlinka
    private static colorHDR Trilinear<T>(byte[] data, int3 size, in float3 uvw, VolumeWrap wrap) where T : ITexelReader
    {
        int width = size.x, height = size.y, depth = size.z;
        float u = Prepare(uvw.x, wrap);
        float v = Prepare(uvw.y, wrap);
        float w = Prepare(uvw.z, wrap);

        float x = u * width - 0.5f;
        float y = v * height - 0.5f;
        float z = w * depth - 0.5f;
        float fx = MathF.Floor(x);
        float fy = MathF.Floor(y);
        float fz = MathF.Floor(z);
        float across = x - fx;
        float down = y - fy;
        float blend = z - fz;
        int x0 = (int)fx, y0 = (int)fy, s0 = (int)fz;
        int x1 = Tap(x0 + 1, width, wrap);
        int y1 = Tap(y0 + 1, height, wrap);
        int s1 = Tap(s0 + 1, depth, wrap);
        x0 = Tap(x0, width, wrap);
        y0 = Tap(y0, height, wrap);
        s0 = Tap(s0, depth, wrap);

        int plane = width * height;
        var a = Bilinear<T>(data, s0 * plane, width, x0, x1, y0, y1, across, down);
        if (s1 == s0 || blend <= 0f)
            return a;
        var b = Bilinear<T>(data, s1 * plane, width, x0, x1, y0, y1, across, down);
        return a + (b - a) * blend;
    }

    private static colorHDR Bilinear<T>(byte[] data, int slice, int width, int x0, int x1, int y0, int y1, float across, float down)
        where T : ITexelReader
    {
        int row0 = slice + y0 * width;
        int row1 = slice + y1 * width;
        var a = T.Read(data, row0 + x0);
        var b = T.Read(data, row0 + x1);
        var c = T.Read(data, row1 + x0);
        var d = T.Read(data, row1 + x1);
        float keepX = 1f - across;
        float keepY = 1f - down;
        return new colorHDR(
            (a.r * keepX + b.r * across) * keepY + (c.r * keepX + d.r * across) * down,
            (a.g * keepX + b.g * across) * keepY + (c.g * keepX + d.g * across) * down,
            (a.b * keepX + b.b * across) * keepY + (c.b * keepX + d.b * across) * down,
            (a.a * keepX + b.a * across) * keepY + (c.a * keepX + d.a * across) * down);
    }

    // a tap past the edge is transparent black, so it gets its own walk rather than a test in every other one
    private static colorHDR TrilinearBorder<T>(byte[] data, int3 size, in float3 uvw) where T : ITexelReader
    {
        int width = size.x, height = size.y, depth = size.z;
        float x = Prepare(uvw.x, VolumeWrap.Border) * width - 0.5f;
        float y = Prepare(uvw.y, VolumeWrap.Border) * height - 0.5f;
        float z = Prepare(uvw.z, VolumeWrap.Border) * depth - 0.5f;
        float fx = MathF.Floor(x), fy = MathF.Floor(y), fz = MathF.Floor(z);
        float across = x - fx, down = y - fy, blend = z - fz;
        int x0 = (int)fx, y0 = (int)fy, s0 = (int)fz;
        var result = default(colorHDR);
        for (int k = 0; k < 2; k++)
        {
            int s = s0 + k;
            float ws = k == 0 ? 1f - blend : blend;
            if (s < 0 || s >= depth || ws == 0f)
                continue;
            for (int j = 0; j < 2; j++)
            {
                int row = y0 + j;
                float wy = j == 0 ? 1f - down : down;
                if (row < 0 || row >= height || wy == 0f)
                    continue;
                for (int i = 0; i < 2; i++)
                {
                    int column = x0 + i;
                    float wx = i == 0 ? 1f - across : across;
                    if (column < 0 || column >= width || wx == 0f)
                        continue;
                    result = result + T.Read(data, (s * height + row) * width + column) * (wx * wy * ws);
                }
            }
        }
        return result;
    }

    private static colorHDR Nearest<T>(byte[] data, int3 size, in float3 uvw, VolumeWrap wrap) where T : ITexelReader
    {
        int x = Tap((int)MathF.Floor(Prepare(uvw.x, wrap) * size.x), size.x, wrap);
        int y = Tap((int)MathF.Floor(Prepare(uvw.y, wrap) * size.y), size.y, wrap);
        int z = Tap((int)MathF.Floor(Prepare(uvw.z, wrap) * size.z), size.z, wrap);
        if (x < 0 || y < 0 || z < 0)
            return default;
        return T.Read(data, (z * size.y + y) * size.x + x);
    }

    // into the span each wrap repeats over, so no coordinate is too big to count in texels
    private static float Prepare(float t, VolumeWrap wrap)
    {
        if (!float.IsFinite(t))
            t = 0f;
        switch (wrap)
        {
            case VolumeWrap.Repeat:
                return t - MathF.Floor(t);
            case VolumeWrap.Clamp:
                return t < 0f ? 0f : t > 1f ? 1f : t;
            case VolumeWrap.Mirror:
                return t - 2f * MathF.Floor(t * 0.5f);
            default:
                return t < -1f ? -1f : t > 2f ? 2f : t;
        }
    }

    // -1 for a Border tap outside
    private static int Tap(int i, int size, VolumeWrap wrap)
    {
        switch (wrap)
        {
            case VolumeWrap.Repeat:
                {
                    int wrapped = i % size;
                    return wrapped < 0 ? wrapped + size : wrapped;
                }
            case VolumeWrap.Clamp:
                return i < 0 ? 0 : i >= size ? size - 1 : i;
            case VolumeWrap.Mirror:
                {
                    int period = size * 2;
                    int m = i % period;
                    if (m < 0)
                        m += period;
                    return m < size ? m : period - 1 - m;
                }
            case VolumeWrap.MirrorOnce:
                {
                    int m = i < 0 ? -1 - i : i;
                    return m >= size ? size - 1 : m;
                }
            default:
                return i < 0 || i >= size ? -1 : i;
        }
    }

    private interface ITexelReader
    {
        static abstract colorHDR Read(byte[] data, int index);
    }

    // the taps are always inside the level by construction so the reads skip the bounds checks, eight texels a
    // sample, four of them each -xlinka
    private readonly struct Bytes : ITexelReader
    {
        public static colorHDR Read(byte[] data, int index)
        {
            ref byte texel = ref Unsafe.Add(ref MemoryMarshal.GetArrayDataReference(data), index * 4);
            return new colorHDR(texel * Inverse, Unsafe.Add(ref texel, 1) * Inverse, Unsafe.Add(ref texel, 2) * Inverse,
                Unsafe.Add(ref texel, 3) * Inverse);
        }
    }

    // Cache all half-to-float conversions in a 256 KB table; scalar conversion costs more than the surrounding interpolation. - xlinka
    private readonly struct Halves : ITexelReader
    {
        public static colorHDR Read(byte[] data, int index)
        {
            ref ushort texel = ref Unsafe.As<byte, ushort>(ref Unsafe.Add(ref MemoryMarshal.GetArrayDataReference(data), index * 8));
            ref float table = ref MemoryMarshal.GetArrayDataReference(HalfTable.Values);
            return new colorHDR(Unsafe.Add(ref table, Little(texel)), Unsafe.Add(ref table, Little(Unsafe.Add(ref texel, 1))),
                Unsafe.Add(ref table, Little(Unsafe.Add(ref texel, 2))), Unsafe.Add(ref table, Little(Unsafe.Add(ref texel, 3))));
        }

        private static int Little(ushort bits) => BitConverter.IsLittleEndian ? bits : BinaryPrimitives.ReverseEndianness(bits);
    }

    private static class HalfTable
    {
        public static readonly float[] Values = Build();

        private static float[] Build()
        {
            var values = new float[65536];
            for (int i = 0; i < values.Length; i++)
                values[i] = (float)BitConverter.UInt16BitsToHalf((ushort)i);
            return values;
        }
    }

    // MIPS

    // each level the mean of the 2x2x2 below it (fewer along an axis already at 1). bytes round to nearest
    public VolumeTexels WithMips()
    {
        int count = LevelCount(Width, Height, Depth);
        if (_levels.Length == count)
            return this;
        var levels = new byte[count][];
        levels[0] = _levels[0];
        int bpp = BytesPerTexel;
        for (int mip = 1; mip < count; mip++)
        {
            var from = LevelSize(mip - 1);
            var to = LevelSize(mip);
            var source = levels[mip - 1];
            var target = new byte[(long)to.x * to.y * to.z * bpp];
            for (int z = 0; z < to.z; z++)
            {
                for (int y = 0; y < to.y; y++)
                {
                    for (int x = 0; x < to.x; x++)
                    {
                        float r = 0f, g = 0f, b = 0f, a = 0f;
                        int n = 0;
                        for (int dz = 0; dz < (from.z > 1 ? 2 : 1); dz++)
                        {
                            int sz = System.Math.Min(z * 2 + dz, from.z - 1);
                            for (int dy = 0; dy < (from.y > 1 ? 2 : 1); dy++)
                            {
                                int sy = System.Math.Min(y * 2 + dy, from.y - 1);
                                for (int dx = 0; dx < (from.x > 1 ? 2 : 1); dx++)
                                {
                                    int sx = System.Math.Min(x * 2 + dx, from.x - 1);
                                    int index = (sz * from.y + sy) * from.x + sx;
                                    var c = Format == VolumeTexelFormat.Rgba8 ? Bytes.Read(source, index) : Halves.Read(source, index);
                                    r += c.r; g += c.g; b += c.b; a += c.a;
                                    n++;
                                }
                            }
                        }
                        float inverse = 1f / n;
                        Write(target, Format, (z * to.y + y) * to.x + x, new colorHDR(r * inverse, g * inverse, b * inverse, a * inverse));
                    }
                }
            }
            levels[mip] = target;
        }
        return new VolumeTexels(Width, Height, Depth, Format, levels);
    }

    public VolumeTexels WithoutMips() => _levels.Length == 1 ? this : new VolumeTexels(Width, Height, Depth, Format, new[] { _levels[0] });

    // SHEETS

    // a volume laid out as its slices on one picture, slice 0 top left then along the row then down, columns x rows
    // of them
    // each slice is the pictures size over the counts, leftover texels at the right and bottom unread. slices 0 takes
    // every tile. rows top-down, four bytes a texel or half floats -xlinka
    public static VolumeTexels FromSheet(ReadOnlySpan<byte> picture, int width, int height, bool half, int columns, int rows, int slices = 0)
    {
        if (width < 1 || height < 1)
            throw new ArgumentOutOfRangeException(nameof(width));
        var format = half ? VolumeTexelFormat.RgbaHalf : VolumeTexelFormat.Rgba8;
        int bpp = BytesPer(format);
        if (picture.Length < (long)width * height * bpp)
            throw new ArgumentException("not enough pixels for the size", nameof(picture));
        columns = System.Math.Clamp(columns, 1, width);
        rows = System.Math.Clamp(rows, 1, height);
        int total = columns * rows;
        slices = slices > 0 ? System.Math.Min(slices, total) : total;
        int sliceWidth = System.Math.Max(1, width / columns);
        int sliceHeight = System.Math.Max(1, height / rows);
        if (!Fits(sliceWidth, sliceHeight, slices))
            throw new ArgumentOutOfRangeException(nameof(slices), $"{sliceWidth}x{sliceHeight}x{slices} is too big a volume");

        var level = new byte[(long)sliceWidth * sliceHeight * slices * bpp];
        int rowBytes = sliceWidth * bpp;
        for (int s = 0; s < slices; s++)
        {
            int left = (s % columns) * sliceWidth;
            int top = (s / columns) * sliceHeight;
            for (int y = 0; y < sliceHeight; y++)
            {
                var from = picture.Slice(((top + y) * width + left) * bpp, rowBytes);
                from.CopyTo(level.AsSpan(((s * sliceHeight + y) * sliceWidth) * bpp, rowBytes));
            }
        }
        return new VolumeTexels(sliceWidth, sliceHeight, slices, format, new[] { level });
    }
}
