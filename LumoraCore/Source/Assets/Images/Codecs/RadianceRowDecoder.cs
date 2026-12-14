// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Buffers.Binary;
using System.IO;
using System.Text;

namespace Lumora.Core.Assets;

// Radiance pictures, RGBE or XYZE, flat, run-length scanlines and the older repeat-the-last-pixel runs, any of the eight
// orientations. rows come out top-down as RGBA half floats - xlinka
public static class RadianceRowDecoder
{
    private readonly record struct Layout(bool Xyz, int DataAt, bool RowsFirst, bool FirstReversed, bool SecondReversed,
        int Lines, int Length, int Width, int Height);

    public static bool IsRadiance(ReadOnlySpan<byte> d) => d.Length >= 2 && d[0] == '#' && d[1] == '?';

    // whole picture. a broken file throws InvalidDataException with a short reason
    public static byte[] DecodeHalf(byte[] d, out int width, out int height)
    {
        var layout = ReadLayout(d);
        width = layout.Width;
        height = layout.Height;
        if ((long)width * height * 8 > int.MaxValue)
            throw new InvalidDataException($"Radiance picture {width}x{height} is too big to hold whole");
        var result = new byte[(long)width * height * 8];
        var scan = new byte[layout.Length * 4];
        Span<byte> last = stackalloc byte[4];
        Span<float> rgb = stackalloc float[3];
        int at = layout.DataAt;
        for (int line = 0; line < layout.Lines; line++)
        {
            at = ReadScanline(d, at, layout.Length, scan, last);
            if (at < 0)
                throw new InvalidDataException($"Radiance scanline {line} is broken or cut short");
            for (int i = 0; i < layout.Length; i++)
            {
                int first = layout.FirstReversed ? layout.Lines - 1 - line : line;
                int second = layout.SecondReversed ? layout.Length - 1 - i : i;
                int x = layout.RowsFirst ? second : first;
                int y = layout.RowsFirst ? first : second;
                Texel(scan, i * 4, layout.Xyz, rgb);
                long o = ((long)y * width + x) * 8;
                var target = result.AsSpan((int)o, 8);
                BinaryPrimitives.WriteUInt16LittleEndian(target, ExrDecoder.HalfBits(rgb[0]));
                BinaryPrimitives.WriteUInt16LittleEndian(target.Slice(2), ExrDecoder.HalfBits(rgb[1]));
                BinaryPrimitives.WriteUInt16LittleEndian(target.Slice(4), ExrDecoder.HalfBits(rgb[2]));
                BinaryPrimitives.WriteUInt16LittleEndian(target.Slice(6), 0x3C00);
            }
        }
        return result;
    }

    // box-averaged into the target size a scanline at a time, top-down rows of left to right pixels only, null
    // otherwise so the caller decodes whole
    public static byte[]? DecodeReducedHalf(byte[] hdr, int targetWidth, int targetHeight)
    {
        try
        {
            return Reduce(hdr, targetWidth, targetHeight);
        }
        catch (Exception)
        {
            return null;
        }
    }

    private static byte[]? Reduce(byte[] d, int targetWidth, int targetHeight)
    {
        var layout = ReadLayout(d);
        if (!layout.RowsFirst || layout.FirstReversed || layout.SecondReversed)
            return null;
        int w = layout.Width, h = layout.Height;

        var sums = new double[targetWidth * 3];
        var columnOf = new int[w];
        var columnCount = new int[targetWidth];
        for (int x = 0; x < w; x++)
        {
            columnOf[x] = (int)((long)x * targetWidth / w);
            columnCount[columnOf[x]]++;
        }
        var rowCount = new int[targetHeight];
        for (int y = 0; y < h; y++)
            rowCount[(int)((long)y * targetHeight / h)]++;

        var result = new byte[(long)targetWidth * targetHeight * 8];
        var scan = new byte[w * 4];
        Span<byte> last = stackalloc byte[4];
        Span<float> rgb = stackalloc float[3];
        int at = layout.DataAt;
        int openRow = -1;
        for (int y = 0; y < h; y++)
        {
            at = ReadScanline(d, at, w, scan, last);
            if (at < 0)
                return null;
            int row = (int)((long)y * targetHeight / h);
            if (row != openRow)
            {
                if (openRow >= 0)
                    Flush(sums, result, openRow, targetWidth, columnCount, rowCount[openRow]);
                openRow = row;
            }
            for (int x = 0; x < w; x++)
            {
                Texel(scan, x * 4, layout.Xyz, rgb);
                int o = columnOf[x] * 3;
                sums[o] += ExrDecoder.InRange(rgb[0]);
                sums[o + 1] += ExrDecoder.InRange(rgb[1]);
                sums[o + 2] += ExrDecoder.InRange(rgb[2]);
            }
        }
        if (openRow >= 0)
            Flush(sums, result, openRow, targetWidth, columnCount, rowCount[openRow]);
        return result;
    }

    private static void Flush(double[] sums, byte[] result, int row, int width, int[] columnCount, int rows)
    {
        long o = (long)row * width * 8;
        for (int x = 0; x < width; x++, o += 8)
        {
            double n = System.Math.Max(1, columnCount[x]) * (double)System.Math.Max(1, rows);
            var target = result.AsSpan((int)o, 8);
            BinaryPrimitives.WriteUInt16LittleEndian(target, ExrDecoder.HalfBits((float)(sums[x * 3] / n)));
            BinaryPrimitives.WriteUInt16LittleEndian(target.Slice(2), ExrDecoder.HalfBits((float)(sums[x * 3 + 1] / n)));
            BinaryPrimitives.WriteUInt16LittleEndian(target.Slice(4), ExrDecoder.HalfBits((float)(sums[x * 3 + 2] / n)));
            BinaryPrimitives.WriteUInt16LittleEndian(target.Slice(6), 0x3C00);
        }
        Array.Clear(sums);
    }

    // shared exponent, mantissa times 2^(e - 136), a zero exponent is black
    private static void Texel(byte[] scan, int at, bool xyz, Span<float> rgb)
    {
        int e = scan[at + 3];
        if (e == 0)
        {
            rgb[0] = rgb[1] = rgb[2] = 0f;
            return;
        }
        float f = MathF.ScaleB(1f, e - (128 + 8));
        float a = scan[at] * f, b = scan[at + 1] * f, c = scan[at + 2] * f;
        if (!xyz)
        {
            rgb[0] = a;
            rgb[1] = b;
            rgb[2] = c;
            return;
        }
        var m = XyzToRgb;
        rgb[0] = m[0] * a + m[1] * b + m[2] * c;
        rgb[1] = m[3] * a + m[4] * b + m[5] * c;
        rgb[2] = m[6] * a + m[7] * b + m[8] * c;
    }

    // the format's own primaries with an equal energy white
    private static readonly float[] XyzToRgb = BuildXyzToRgb();

    private static float[] BuildXyzToRgb()
    {
        double[] x = { 0.640, 0.290, 0.150 }, y = { 0.330, 0.600, 0.060 };
        double wx = 1.0 / 3.0, wy = 1.0 / 3.0;
        var p = new double[9];
        for (int i = 0; i < 3; i++)
        {
            p[i] = x[i] / y[i];
            p[3 + i] = 1.0;
            p[6 + i] = (1.0 - x[i] - y[i]) / y[i];
        }
        var inverse = Invert(p);
        double white0 = wx / wy, white1 = 1.0, white2 = (1.0 - wx - wy) / wy;
        var s = new double[3];
        for (int i = 0; i < 3; i++)
            s[i] = inverse[i * 3] * white0 + inverse[i * 3 + 1] * white1 + inverse[i * 3 + 2] * white2;
        var toXyz = new double[9];
        for (int r = 0; r < 3; r++)
            for (int c = 0; c < 3; c++)
                toXyz[r * 3 + c] = p[r * 3 + c] * s[c];
        var toRgb = Invert(toXyz);
        var result = new float[9];
        for (int i = 0; i < 9; i++)
            result[i] = (float)toRgb[i];
        return result;
    }

    private static double[] Invert(double[] m)
    {
        double a = m[0], b = m[1], c = m[2], d = m[3], e = m[4], f = m[5], g = m[6], h = m[7], i = m[8];
        double det = a * (e * i - f * h) - b * (d * i - f * g) + c * (d * h - e * g);
        return new[]
        {
            (e * i - f * h) / det, (c * h - b * i) / det, (b * f - c * e) / det,
            (f * g - d * i) / det, (a * i - c * g) / det, (c * d - a * f) / det,
            (d * h - e * g) / det, (b * g - a * h) / det, (a * e - b * d) / det,
        };
    }

    // text lines up to a blank one, then the size line naming scanline order and direction
    private static Layout ReadLayout(byte[] d)
    {
        if (!IsRadiance(d))
            throw new InvalidDataException("not a Radiance file");
        int at = 0;
        bool xyz = false;
        bool blank = false;
        int line = 0;
        int limit = System.Math.Min(d.Length, 1 << 20);
        string? size = null;
        for (; at < limit; at++)
        {
            if (d[at] != '\n')
                continue;
            string text = Encoding.ASCII.GetString(d, line, at - line).Trim();
            if (blank)
            {
                size = text;
                at++;
                break;
            }
            if (text.StartsWith("FORMAT=", StringComparison.Ordinal))
            {
                if (text.Contains("xyze", StringComparison.OrdinalIgnoreCase))
                    xyz = true;
                else if (!text.Contains("rgbe", StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException($"Radiance {text} is not read here");
            }
            blank = text.Length == 0 && line > 0;
            line = at + 1;
        }
        if (size == null)
            throw new InvalidDataException("Radiance size line is missing");

        var parts = size.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length != 4 || parts[0].Length != 2 || parts[2].Length != 2
            || !int.TryParse(parts[1], out int lines) || !int.TryParse(parts[3], out int length) || lines <= 0 || length <= 0)
            throw new InvalidDataException($"Radiance size line '{size}' is not understood");
        char firstAxis = char.ToUpperInvariant(parts[0][1]);
        char secondAxis = char.ToUpperInvariant(parts[2][1]);
        if (firstAxis == secondAxis || firstAxis is not ('X' or 'Y') || secondAxis is not ('X' or 'Y')
            || parts[0][0] is not ('+' or '-') || parts[2][0] is not ('+' or '-'))
            throw new InvalidDataException($"Radiance size line '{size}' is not understood");
        if (lines > 65536 || length > 65536)
            throw new InvalidDataException("Radiance picture is out of range");

        // -Y is top to bottom, +X left to right, the usual case
        bool rowsFirst = firstAxis == 'Y';
        bool firstReversed = rowsFirst ? parts[0][0] == '+' : parts[0][0] == '-';
        bool secondReversed = rowsFirst ? parts[2][0] == '-' : parts[2][0] == '+';
        int width = rowsFirst ? length : lines;
        int height = rowsFirst ? lines : length;
        return new Layout(xyz, at, rowsFirst, firstReversed, secondReversed, lines, length, width, height);
    }

    // one scanline into scan, the next scanline's offset back or -1. last carries the previous pixel for old runs
    private static int ReadScanline(byte[] d, int at, int length, byte[] scan, Span<byte> last)
    {
        if (length < 8 || length > 0x7fff || at + 4 > d.Length || d[at] != 2)
            return ReadOld(d, at, length, scan, 0, last);
        if (d[at + 1] != 2 || (d[at + 2] & 0x80) != 0)
        {
            scan[0] = 2;
            scan[1] = d[at + 1];
            scan[2] = d[at + 2];
            scan[3] = d[at + 3];
            scan.AsSpan(0, 4).CopyTo(last);
            return ReadOld(d, at + 4, length, scan, 1, last);
        }
        if ((d[at + 2] << 8 | d[at + 3]) != length)
            return -1;
        at += 4;
        for (int c = 0; c < 4; c++)
        {
            int x = 0;
            while (x < length)
            {
                if (at >= d.Length)
                    return -1;
                int code = d[at++];
                if (code > 128)
                {
                    code &= 127;
                    if (code > length - x || at >= d.Length)
                        return -1;
                    byte v = d[at++];
                    for (int i = 0; i < code; i++)
                        scan[(x + i) * 4 + c] = v;
                }
                else
                {
                    if (code > length - x || at + code > d.Length)
                        return -1;
                    for (int i = 0; i < code; i++)
                        scan[(x + i) * 4 + c] = d[at + i];
                    at += code;
                }
                x += code;
            }
        }
        scan.AsSpan((length - 1) * 4, 4).CopyTo(last);
        return at;
    }

    // flat pixels, where 1 1 1 n repeats the pixel before n times, consecutive repeats count in bytes of 8 bits more
    private static int ReadOld(byte[] d, int at, int length, byte[] scan, int x, Span<byte> last)
    {
        int shift = 0;
        while (x < length)
        {
            if (at + 4 > d.Length)
                return -1;
            if (d[at] == 1 && d[at + 1] == 1 && d[at + 2] == 1)
            {
                long count = (long)d[at + 3] << shift;
                if (count > length - x)
                    return -1;
                for (long i = 0; i < count; i++, x++)
                    last.CopyTo(scan.AsSpan(x * 4, 4));
                shift += 8;
            }
            else
            {
                scan[x * 4] = d[at];
                scan[x * 4 + 1] = d[at + 1];
                scan[x * 4 + 2] = d[at + 2];
                scan[x * 4 + 3] = d[at + 3];
                scan.AsSpan(x * 4, 4).CopyTo(last);
                x++;
                shift = 0;
            }
            at += 4;
        }
        return at;
    }
}
