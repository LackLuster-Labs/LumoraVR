// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Lumora.Core.Assets;
using Lumora.Core.Math;

namespace Lumora.Core.Components.UI;

// finds the avatar inside its square saved picture so a tall card can crop in on the body. a wide one like an
// animal from the side is fitted whole, a crop would cut its head off - xlinka
internal sealed class BigAvatarShape
{
    private const int Bins = 64;
    private const byte Solid = 24;
    private const float Margin = 0.03f;
    // a cut that keeps less than this share of the avatar isnt used, its shown whole
    private const float Enough = 0.92f;

    private readonly float _aspect;
    private readonly bool _photo;
    private readonly float _left, _top, _right, _bottom;
    // share of the solid pixels left of each bin edge
    private readonly float[] _sum = new float[Bins + 1];

    private BigAvatarShape(float aspect, bool photo, float left, float top, float right, float bottom)
    {
        _aspect = aspect;
        _photo = photo;
        _left = left;
        _top = top;
        _right = right;
        _bottom = bottom;
    }

    // off the main thread, reads every fourth pixel
    public static BigAvatarShape? Read(byte[] encoded)
    {
        byte[]? rgba;
        int w, h;
        try
        {
            rgba = TextureVariantStore.DecodeRgba(encoded, out w, out h);
        }
        catch (Exception)
        {
            return null;
        }
        if (rgba == null || w <= 0 || h <= 0)
            return null;
        int x0 = w, x1 = -1, y0 = h, y1 = -1;
        var mass = new float[Bins];
        long clear = 0, all = 0, solid = 0;
        for (int y = 0; y < h; y += 2)
        {
            for (int x = 0; x < w; x += 2)
            {
                all++;
                if (rgba[(y * w + x) * 4 + 3] < Solid)
                {
                    clear++;
                    continue;
                }
                solid++;
                mass[x * Bins / w]++;
                if (x < x0) x0 = x;
                if (x > x1) x1 = x;
                if (y < y0) y0 = y;
                if (y > y1) y1 = y;
            }
        }
        bool photo = clear * 50 < all || solid == 0;
        if (photo)
            return new BigAvatarShape((float)w / h, true, 0f, 0f, 1f, 1f);
        var shape = new BigAvatarShape((float)w / h, false, (float)x0 / w, (float)y0 / h, MathF.Min(1f, (x1 + 2f) / w), MathF.Min(1f, (y1 + 2f) / h));
        float sum = 0f;
        for (int i = 0; i < Bins; i++)
        {
            sum += mass[i];
            shape._sum[i + 1] = sum / solid;
        }
        return shape;
    }

    // the part of the picture to draw, 0..1 from the top left. boxAspect = width over height, fit = draw it whole inside
    // the box
    public Rect Window(float boxAspect, out bool fit)
    {
        fit = false;
        // share of the pictures width the box takes at full height, over 1 and the box is the wider one
        float wide = boxAspect / _aspect;
        if (_photo)
        {
            if (wide <= 1f)
                return new Rect((1f - wide) * 0.5f, 0f, wide, 1f);
            // a face is near the top of a tall photo
            float tall = 1f / wide;
            return new Rect(0f, (1f - tall) * 0.15f, 1f, tall);
        }
        float top = MathF.Max(0f, _top - Margin);
        float height = MathF.Min(1f, _bottom + Margin) - top;
        float width = height * wide;
        float left = MathF.Max(0f, _left - Margin);
        float right = MathF.Min(1f, _right + Margin);
        if (width >= right - left)
        {
            if (width > 1f)
            {
                fit = true;
                return new Rect(left, top, right - left, height);
            }
            return new Rect(Slide((left + right - width) * 0.5f, width), top, width, height);
        }
        float at = Slide(Middle() - width * 0.5f, width);
        if (Share(at + width) - Share(at) >= Enough)
            return new Rect(at, top, width, height);
        fit = true;
        return new Rect(left, top, right - left, height);
    }

    private static float Slide(float at, float width) => System.Math.Clamp(at, 0f, MathF.Max(0f, 1f - width));

    private float Share(float x)
    {
        float at = System.Math.Clamp(x, 0f, 1f) * Bins;
        int bin = System.Math.Min(Bins - 1, (int)at);
        return _sum[bin] + (_sum[bin + 1] - _sum[bin]) * (at - bin);
    }

    // the column with half the solid part on either side
    private float Middle()
    {
        for (int i = 0; i < Bins; i++)
        {
            if (_sum[i + 1] >= 0.5f)
            {
                float step = _sum[i + 1] - _sum[i];
                return (i + (step > 0f ? (0.5f - _sum[i]) / step : 0.5f)) / Bins;
            }
        }
        return 0.5f;
    }
}
