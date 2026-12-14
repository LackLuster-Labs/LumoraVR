// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Buffers.Binary;
using System.Threading.Tasks;
using Lumora.Core.Math;

namespace Lumora.Core.Assets;

// negate Z for face strips and crosses and rotate mirror balls 180 degrees around up
// the centre of the input must face forward without mirroring - xlinka
public static class CubemapPicture
{
    private readonly record struct Cell(int X, int Y, bool Turned);

    private sealed record Grid(int Columns, int Rows, Cell[] Cells);

    // cells in CubemapFace order, counted in faces
    private static readonly Grid HorizontalStrip = new(6, 1, new Cell[]
    {
        new(0, 0, false), new(1, 0, false), new(2, 0, false), new(3, 0, false), new(4, 0, false), new(5, 0, false),
    });

    private static readonly Grid VerticalStrip = new(1, 6, new Cell[]
    {
        new(0, 0, false), new(0, 1, false), new(0, 2, false), new(0, 3, false), new(0, 4, false), new(0, 5, false),
    });

    // +Y over the second column, -X +Z +X -Z across the middle, -Y under the second column
    private static readonly Grid HorizontalCross = new(4, 3, new Cell[]
    {
        new(2, 1, false), new(0, 1, false), new(1, 0, false), new(1, 2, false), new(1, 1, false), new(3, 1, false),
    });

    // same cross stood up, -Z hangs under -Y drawn upside down, of course
    private static readonly Grid VerticalCross = new(3, 4, new Cell[]
    {
        new(2, 1, false), new(0, 1, false), new(1, 0, false), new(1, 2, false), new(1, 1, false), new(1, 3, true),
    });

    private static Grid? GridOf(CubemapLayout layout) => layout switch
    {
        CubemapLayout.HorizontalStrip => HorizontalStrip,
        CubemapLayout.VerticalStrip => VerticalStrip,
        CubemapLayout.HorizontalCross => HorizontalCross,
        CubemapLayout.VerticalCross => VerticalCross,
        _ => null,
    };

    public static string Describe(CubemapLayout layout) => layout switch
    {
        CubemapLayout.Panorama => "panorama",
        CubemapLayout.Auto => "picked from the picture",
        CubemapLayout.HorizontalStrip => "row of faces",
        CubemapLayout.VerticalStrip => "column of faces",
        CubemapLayout.HorizontalCross => "cross",
        CubemapLayout.VerticalCross => "upright cross",
        CubemapLayout.SphereMap => "mirror ball",
        _ => layout.ToString(),
    };

    // resolves Auto. the files own size picks, before any size cap shrank it, so every machine picks the same
    // a cross or ball also needs the cells round it empty so a photo the same shape still wraps as a panorama
    public static CubemapLayout Resolve(CubemapLayout layout, byte[] pixels, int width, int height, bool half, int sourceWidth, int sourceHeight)
    {
        if (layout != CubemapLayout.Auto)
            return layout;
        long w = sourceWidth > 0 ? sourceWidth : width;
        long h = sourceHeight > 0 ? sourceHeight : height;
        if (w == 6 * h)
            return CubemapLayout.HorizontalStrip;
        if (h == 6 * w)
            return CubemapLayout.VerticalStrip;
        if (3 * w == 4 * h)
            return GapsEmpty(HorizontalCross, pixels, width, height, half) ? CubemapLayout.HorizontalCross : CubemapLayout.Panorama;
        if (4 * w == 3 * h)
            return GapsEmpty(VerticalCross, pixels, width, height, half) ? CubemapLayout.VerticalCross : CubemapLayout.Panorama;
        if (w == h)
            return CornersEmpty(pixels, width, height, half) ? CubemapLayout.SphereMap : CubemapLayout.Panorama;
        return CubemapLayout.Panorama;
    }

    // the width of a panorama holding as much, so every layout picks its face size the same way
    public static int DetailWidth(CubemapLayout layout, int width, int height) => layout switch
    {
        CubemapLayout.HorizontalStrip => 4 * System.Math.Min(width / 6, height),
        CubemapLayout.VerticalStrip => 4 * System.Math.Min(width, height / 6),
        CubemapLayout.HorizontalCross => 4 * System.Math.Min(width / 4, height / 3),
        CubemapLayout.VerticalCross => 4 * System.Math.Min(width / 3, height / 4),
        CubemapLayout.SphereMap => System.Math.Max(width, height),
        _ => width,
    };

    // RGBA8, or half-float RGBA with half set. a panorama goes through CubemapProjector
    public static byte[][] Project(byte[] pixels, int width, int height, bool half, CubemapLayout layout, int faceSize)
    {
        if (pixels == null)
            throw new ArgumentNullException(nameof(pixels));
        int texel = half ? 8 : 4;
        if (width <= 0 || height <= 0 || pixels.LongLength < (long)width * height * texel)
            throw new ArgumentException("Picture buffer is smaller than its declared size", nameof(pixels));
        if (faceSize < CubemapAsset.MinFaceSize)
            throw new ArgumentOutOfRangeException(nameof(faceSize));
        var grid = GridOf(layout);
        if (grid == null && layout != CubemapLayout.SphereMap)
            throw new ArgumentException($"{layout} is not a layout read here", nameof(layout));

        var faces = new byte[6][];
        Parallel.For(0, 6, faceIndex =>
        {
            var face = (CubemapFace)faceIndex;
            var target = new byte[faceSize * faceSize * texel];
            float inv = 1f / faceSize;
            for (int y = 0; y < faceSize; y++)
            {
                float t = (y + 0.5f) * inv;
                for (int x = 0; x < faceSize; x++)
                {
                    float s = (x + 0.5f) * inv;
                    var dir = CubemapProjector.FaceDirection(face, s, t);
                    var spot = grid != null ? InGrid(grid, dir, width, height) : InBall(dir, width, height);
                    Read(pixels, width, half, spot, target, (y * faceSize + x) * texel);
                }
            }
            faces[faceIndex] = target;
        });
        return faces;
    }

    private readonly record struct Spot(float X, float Y, int MinX, int MaxX, int MinY, int MaxY);

    // kept to its own cell, a filter reaching over the edge would pull in the next face or the empty corner
    private static Spot InGrid(Grid grid, in float3 dir, int width, int height)
    {
        var face = CubemapProjector.DirectionToFace(new float3(dir.x, dir.y, -dir.z), out float s, out float t);
        var cell = grid.Cells[(int)face];
        if (cell.Turned)
        {
            s = 1f - s;
            t = 1f - t;
        }
        float cellWidth = (float)width / grid.Columns;
        float cellHeight = (float)height / grid.Rows;
        int minX = System.Math.Min((int)MathF.Round(cell.X * cellWidth), width - 1);
        int maxX = System.Math.Clamp((int)MathF.Round((cell.X + 1) * cellWidth) - 1, minX, width - 1);
        int minY = System.Math.Min((int)MathF.Round(cell.Y * cellHeight), height - 1);
        int maxY = System.Math.Clamp((int)MathF.Round((cell.Y + 1) * cellHeight) - 1, minY, height - 1);
        return new Spot(
            (cell.X + System.Math.Clamp(s, 0f, 1f)) * cellWidth,
            (cell.Y + System.Math.Clamp(t, 0f, 1f)) * cellHeight,
            minX, maxX, minY, maxY);
    }

    // the usual mirror-ball lookup, middle looks back along +z and the rim is straight behind the ball
    private static Spot InBall(in float3 dir, int width, int height)
    {
        float length = MathF.Sqrt(dir.x * dir.x + dir.y * dir.y + dir.z * dir.z);
        float bx = -dir.x / length;
        float by = dir.y / length;
        float bz = -dir.z / length;
        float m = 2f * MathF.Sqrt(bx * bx + by * by + (bz + 1f) * (bz + 1f));
        if (m < 1e-6f)
            m = 1e-6f;
        float s = bx / m + 0.5f;
        float up = by / m + 0.5f;
        return new Spot(s * width, (1f - up) * height, 0, width - 1, 0, height - 1);
    }

    // bilinear, clamped to the spot's pixels
    private static void Read(byte[] pixels, int width, bool half, in Spot spot, byte[] target, int at)
    {
        float fx = spot.X - 0.5f;
        float fy = spot.Y - 0.5f;
        int x0 = (int)MathF.Floor(fx);
        int y0 = (int)MathF.Floor(fy);
        float tx = fx - x0;
        float ty = fy - y0;
        int x1 = System.Math.Clamp(x0 + 1, spot.MinX, spot.MaxX);
        int y1 = System.Math.Clamp(y0 + 1, spot.MinY, spot.MaxY);
        x0 = System.Math.Clamp(x0, spot.MinX, spot.MaxX);
        y0 = System.Math.Clamp(y0, spot.MinY, spot.MaxY);

        if (half)
        {
            int h00 = (y0 * width + x0) * 8, h10 = (y0 * width + x1) * 8;
            int h01 = (y1 * width + x0) * 8, h11 = (y1 * width + x1) * 8;
            for (int c = 0; c < 8; c += 2)
            {
                float top = Half(pixels, h00 + c) + (Half(pixels, h10 + c) - Half(pixels, h00 + c)) * tx;
                float bottom = Half(pixels, h01 + c) + (Half(pixels, h11 + c) - Half(pixels, h01 + c)) * tx;
                BinaryPrimitives.WriteHalfLittleEndian(target.AsSpan(at + c), (Half)(top + (bottom - top) * ty));
            }
            return;
        }

        int i00 = (y0 * width + x0) * 4, i10 = (y0 * width + x1) * 4;
        int i01 = (y1 * width + x0) * 4, i11 = (y1 * width + x1) * 4;
        for (int c = 0; c < 4; c++)
        {
            float top = pixels[i00 + c] + (pixels[i10 + c] - pixels[i00 + c]) * tx;
            float bottom = pixels[i01 + c] + (pixels[i11 + c] - pixels[i01 + c]) * tx;
            target[at + c] = (byte)System.Math.Clamp((int)(top + (bottom - top) * ty + 0.5f), 0, 255);
        }
    }

    private static float Half(byte[] pixels, int at) => (float)BinaryPrimitives.ReadHalfLittleEndian(pixels.AsSpan(at, 2));

    private static bool GapsEmpty(Grid grid, byte[] pixels, int width, int height, bool half)
    {
        float cellWidth = (float)width / grid.Columns;
        float cellHeight = (float)height / grid.Rows;
        for (int y = 0; y < grid.Rows; y++)
        {
            for (int x = 0; x < grid.Columns; x++)
            {
                bool face = false;
                foreach (var cell in grid.Cells)
                    face |= cell.X == x && cell.Y == y;
                if (!face && !Empty(pixels, width, height, half, x * cellWidth, y * cellHeight, cellWidth, cellHeight))
                    return false;
            }
        }
        return true;
    }

    // a corner square a tenth of the side sits wholly outside the circle a ball fills
    private static bool CornersEmpty(byte[] pixels, int width, int height, bool half)
    {
        float w = width * 0.1f;
        float h = height * 0.1f;
        return Empty(pixels, width, height, half, 0f, 0f, w, h)
            && Empty(pixels, width, height, half, width - w, 0f, w, h)
            && Empty(pixels, width, height, half, 0f, height - h, w, h)
            && Empty(pixels, width, height, half, width - w, height - h, w, h);
    }

    private const int Samples = 12;

    // see-through, or one flat colour give or take compression noise. sampled away from the box's edges, where the
    // next face bleeds in
    private static bool Empty(byte[] pixels, int width, int height, bool half, float left, float top, float boxWidth, float boxHeight)
    {
        Span<float> low = stackalloc float[4];
        Span<float> high = stackalloc float[4];
        low.Fill(float.MaxValue);
        high.Fill(float.MinValue);
        for (int j = 0; j < Samples; j++)
        {
            int y = System.Math.Clamp((int)(top + boxHeight * (0.15f + 0.7f * (j + 0.5f) / Samples)), 0, height - 1);
            for (int i = 0; i < Samples; i++)
            {
                int x = System.Math.Clamp((int)(left + boxWidth * (0.15f + 0.7f * (i + 0.5f) / Samples)), 0, width - 1);
                int at = (y * width + x) * (half ? 8 : 4);
                for (int c = 0; c < 4; c++)
                {
                    float v = half ? Half(pixels, at + c * 2) : pixels[at + c] * (1f / 255f);
                    low[c] = MathF.Min(low[c], v);
                    high[c] = MathF.Max(high[c], v);
                }
            }
        }
        if (high[3] <= 1f / 255f)
            return true;
        for (int c = 0; c < 4; c++)
        {
            if (high[c] - low[c] > 0.05f + 0.05f * MathF.Abs(high[c]))
                return false;
        }
        return true;
    }
}
