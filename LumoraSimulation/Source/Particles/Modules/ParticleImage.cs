// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Lumora.Core.Math;

namespace Lumora.Simulation.Particles.Modules;

public enum ParticleImageWrap
{
    // past an edge reads the edge
    Clamp,

    Repeat,
}

// row 0 is the top, v 0 is row 0, texel centres at half steps. immutable once built so any stepping thread can read
// it while the owner swaps in a new one -xlinka
public sealed class ParticleImage
{
    public readonly int Width;
    public readonly int Height;

    // row major, Width * Height
    public readonly colorHDR[] Texels;

    public ParticleImage(int width, int height, colorHDR[] texels)
    {
        if (width < 1 || height < 1)
            throw new ArgumentOutOfRangeException(nameof(width));
        if (texels == null || texels.Length < width * height)
            throw new ArgumentException("not enough texels for the size", nameof(texels));
        Width = width;
        Height = height;
        Texels = texels;
    }

    public colorHDR this[int x, int y] => Texels[y * Width + x];

    public colorHDR Sample(float u, float v) => SampleRect(0, 0, Width, Height, u, v, ParticleImageWrap.Clamp);

    public colorHDR Sample(float u, float v, ParticleImageWrap wrap) => SampleRect(0, 0, Width, Height, u, v, wrap);

    // bilinear inside one rectangle of texels and never reads past its border so atlas tiles dont bleed into each other
    public colorHDR SampleRect(int left, int top, int width, int height, float u, float v, ParticleImageWrap wrap)
    {
        if (!float.IsFinite(u))
            u = 0f;
        if (!float.IsFinite(v))
            v = 0f;
        if (wrap == ParticleImageWrap.Repeat)
        {
            u -= MathF.Floor(u);
            v -= MathF.Floor(v);
        }
        else
        {
            u = u < 0f ? 0f : u > 1f ? 1f : u;
            v = v < 0f ? 0f : v > 1f ? 1f : v;
        }

        float x = u * width - 0.5f;
        float y = v * height - 0.5f;
        float fx = MathF.Floor(x);
        float fy = MathF.Floor(y);
        float across = x - fx;
        float down = y - fy;
        int x0 = (int)fx;
        int y0 = (int)fy;
        int x1 = x0 + 1;
        int y1 = y0 + 1;

        if (wrap == ParticleImageWrap.Repeat)
        {
            x0 = Wrap(x0, width);
            x1 = Wrap(x1, width);
            y0 = Wrap(y0, height);
            y1 = Wrap(y1, height);
        }
        else
        {
            x0 = Clamp(x0, width);
            x1 = Clamp(x1, width);
            y0 = Clamp(y0, height);
            y1 = Clamp(y1, height);
        }

        var texels = Texels;
        int stride = Width;
        int row0 = (top + y0) * stride + left;
        int row1 = (top + y1) * stride + left;
        var a = texels[row0 + x0];
        var b = texels[row0 + x1];
        var c = texels[row1 + x0];
        var d = texels[row1 + x1];
        float keepX = 1f - across;
        float keepY = 1f - down;
        return new colorHDR(
            (a.r * keepX + b.r * across) * keepY + (c.r * keepX + d.r * across) * down,
            (a.g * keepX + b.g * across) * keepY + (c.g * keepX + d.g * across) * down,
            (a.b * keepX + b.b * across) * keepY + (c.b * keepX + d.b * across) * down,
            (a.a * keepX + b.a * across) * keepY + (c.a * keepX + d.a * across) * down);
    }

    private static int Clamp(int value, int size) => value < 0 ? 0 : value >= size ? size - 1 : value;

    private static int Wrap(int value, int size)
    {
        int wrapped = value % size;
        return wrapped < 0 ? wrapped + size : wrapped;
    }
}
