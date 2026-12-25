// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Lumora.Core.Math;

namespace Lumora.Core.Components;

// the look's grade after the curve as one colour table the renderer reads at the picture's own colour, sRGB in and
// sRGB out like the renderer's colour correction. steps, on light unless said: white balance, filter, mixer, contrast
// about middle grey in stops, then lift/gamma/gain and hue on the picture as shown, saturation, then the tables
// - xlinka
public static class PostLutBaker
{
    public const int Size = 32;

    // the renderer reads the table straight at the colour, texel i's middle is (i + 0.5) / size. baked there the middle
    // of the range comes out exact, the end texels hold 0 and 1 themselves or black would come out lifted half a cell
    public static float Input(int index, int size)
        => index <= 0 ? 0f : index >= size - 1 ? 1f : (index + 0.5f) / size;

    // into holds size cubed RGBA8 texels, red fastest, then green, then blue, slice by slice
    public static void Bake(PostLook look, int size, byte[] into)
    {
        if (into.Length < size * size * size * 4)
            throw new ArgumentException("table too small", nameof(into));
        var inputs = new float[size];
        var light = new float[size];
        for (int i = 0; i < size; i++)
        {
            inputs[i] = Input(i, size);
            light[i] = SrgbToLinear(inputs[i]);
        }
        var balance = Balance(look.Temperature, look.Tint);
        bool balanced = look.Temperature != 0f || look.Tint != 0f;
        var lift = look.Lift + new float3(look.LiftOffset, look.LiftOffset, look.LiftOffset);
        var gamma = look.Gamma + new float3(look.GammaOffset, look.GammaOffset, look.GammaOffset);
        var gain = look.Gain + new float3(look.GainOffset, look.GainOffset, look.GainOffset);
        var bend = new float3(1f / MathF.Max(gamma.x, 0.01f), 1f / MathF.Max(gamma.y, 0.01f), 1f / MathF.Max(gamma.z, 0.01f));

        int at = 0;
        for (int b = 0; b < size; b++)
        {
            for (int g = 0; g < size; g++)
            {
                for (int r = 0; r < size; r++)
                {
                    var c = Grade(look, new float3(light[r], light[g], light[b]), balanced, balance, lift, bend, gain);
                    into[at++] = ToByte(c.x);
                    into[at++] = ToByte(c.y);
                    into[at++] = ToByte(c.z);
                    into[at++] = 255;
                }
            }
        }
    }

    // light in, the picture as shown out, 0..1
    public static float3 Grade(PostLook look, float3 c, bool balanced, float3 balance, float3 lift, float3 bend, float3 gain)
    {
        if (balanced)
            c = FromCones(ToCones(c) * balance);
        c *= look.ColorFilter;
        c = new float3(float3.Dot(look.MixRed, c), float3.Dot(look.MixGreen, c), float3.Dot(look.MixBlue, c));
        if (look.AdjustContrast != 1f)
            c = new float3(Contrast(c.x, look.AdjustContrast), Contrast(c.y, look.AdjustContrast), Contrast(c.z, look.AdjustContrast));

        var shown = new float3(LinearToSrgb(c.x), LinearToSrgb(c.y), LinearToSrgb(c.z));
        shown = new float3(
            Pow(gain.x * (shown.x + lift.x * (1f - shown.x)), bend.x),
            Pow(gain.y * (shown.y + lift.y * (1f - shown.y)), bend.y),
            Pow(gain.z * (shown.z + lift.z * (1f - shown.z)), bend.z));
        if (look.HueShift != 0f)
            shown = Hue(Clamp01(shown), look.HueShift / 360f);

        if (look.AdjustSaturation != 1f)
        {
            c = new float3(SrgbToLinear(Saturate(shown.x)), SrgbToLinear(Saturate(shown.y)), SrgbToLinear(Saturate(shown.z)));
            float luma = Luminance(c);
            c = new float3(luma, luma, luma) + (c - new float3(luma, luma, luma)) * look.AdjustSaturation;
            shown = new float3(LinearToSrgb(c.x), LinearToSrgb(c.y), LinearToSrgb(c.z));
        }
        shown = Clamp01(shown);

        for (int i = 0; i < look.TableCount; i++)
        {
            ref readonly var table = ref look.Tables[i];
            if (table.Texels == null || !(table.Contribution > 0f))
                continue;
            shown = float3.Lerp(shown, Clamp01(LookUp(table, shown)), table.Contribution);
        }
        return shown;
    }

    // what the picture as shown becomes through one table
    public static float3 LookUp(in PostLookTable table, float3 shown)
    {
        var at = table.LookupInSRGB ? shown : new float3(SrgbToLinear(shown.x), SrgbToLinear(shown.y), SrgbToLinear(shown.z));
        var texels = table.Texels;
        var uvw = table.CellCentred ? at : new float3(
            (at.x * (texels.Width - 1) + 0.5f) / texels.Width,
            (at.y * (texels.Height - 1) + 0.5f) / texels.Height,
            (at.z * (texels.Depth - 1) + 0.5f) / texels.Depth);
        var found = texels.Sample(uvw, VolumeFilter.Trilinear, VolumeWrap.Clamp);
        var result = new float3(found.r, found.g, found.b);
        return table.LookupInSRGB ? result
            : new float3(LinearToSrgb(result.x), LinearToSrgb(result.y), LinearToSrgb(result.z));
    }

    // gains on the eye's cone responses that take daylight white to the white asked for, so that white comes out
    // neutral. temperature slides the white along the CIE daylight curve, tint across it, -100..100 each
    public static float3 Balance(float temperature, float tint)
    {
        float warm = temperature / 100f;
        float x = 0.31271f - warm * (warm < 0f ? 0.1f : 0.05f);
        float daylightY = 2.87f * x - 3f * x * x - 0.27509507f;
        float y = daylightY + tint / 100f * 0.05f;
        float X = x / y;
        float Z = (1f - x - y) / y;
        var white = new float3(
            0.7328f * X + 0.4296f - 0.1624f * Z,
            -0.7036f * X + 1.6975f + 0.0061f * Z,
            0.0030f * X + 0.0136f + 0.9834f * Z);
        var daylight = new float3(0.94927842f, 1.03539117f, 1.08720683f);
        return new float3(daylight.x / white.x, daylight.y / white.y, daylight.z / white.z);
    }

    // linear Rec.709 light to cone responses and back: CAT02 times the Rec.709 to XYZ matrix, and its inverse
    public static float3 ToCones(float3 c) => new(
        0.39047250f * c.x + 0.54990437f * c.y + 0.00890159f * c.z,
        0.07092586f * c.x + 0.96310739f * c.y + 0.00135809f * c.z,
        0.02314268f * c.x + 0.12801221f * c.y + 0.93605194f * c.z);

    public static float3 FromCones(float3 c) => new(
        2.85831110f * c.x - 1.62870796f * c.y - 0.02481870f * c.z,
        -0.21043478f * c.x + 1.15841493f * c.y + 0.00032046f * c.z,
        -0.04188950f * c.x - 0.11815433f * c.y + 1.06888657f * c.z);

    public static float Luminance(float3 c) => c.x * 0.2126729f + c.y * 0.7151522f + c.z * 0.072175f;

    public static float SrgbToLinear(float c) => c <= 0.04045f ? c / 12.92f : MathF.Pow((c + 0.055f) / 1.055f, 2.4f);

    public static float LinearToSrgb(float c)
    {
        if (!(c > 0f))
            return 0f;
        return c <= 0.0031308f ? c * 12.92f : 1.055f * MathF.Pow(c, 1f / 2.4f) - 0.055f;
    }

    // stops either side of 18% grey scaled, a dark bound stops it reaching for infinity
    private static float Contrast(float c, float contrast)
    {
        const float Grey = 0.18f;
        if (!(c > 1e-6f))
            return 0f;
        return Grey * MathF.Pow(c / Grey, contrast);
    }

    private static float Pow(float value, float power) => value > 0f ? MathF.Pow(value, power) : 0f;

    private static float Saturate(float c) => System.Math.Clamp(c, 0f, 1f);

    private static float3 Clamp01(float3 c) => new(System.Math.Clamp(c.x, 0f, 1f), System.Math.Clamp(c.y, 0f, 1f), System.Math.Clamp(c.z, 0f, 1f));

    private static float3 Hue(float3 c, float turn)
    {
        float max = MathF.Max(c.x, MathF.Max(c.y, c.z));
        float min = MathF.Min(c.x, MathF.Min(c.y, c.z));
        float delta = max - min;
        if (delta <= 0f)
            return c;
        float h;
        if (max == c.x)
            h = ((c.y - c.z) / delta) / 6f;
        else if (max == c.y)
            h = ((c.z - c.x) / delta + 2f) / 6f;
        else
            h = ((c.x - c.y) / delta + 4f) / 6f;
        h += turn;
        h -= MathF.Floor(h);
        float s = delta / max;
        float v = max;
        float sector = h * 6f;
        int i = (int)MathF.Floor(sector) % 6;
        float f = sector - MathF.Floor(sector);
        float p = v * (1f - s);
        float q = v * (1f - s * f);
        float t = v * (1f - s * (1f - f));
        return i switch
        {
            0 => new float3(v, t, p),
            1 => new float3(q, v, p),
            2 => new float3(p, v, t),
            3 => new float3(p, q, v),
            4 => new float3(t, p, v),
            _ => new float3(v, p, q),
        };
    }

    private static byte ToByte(float value) => (byte)System.Math.Clamp((int)MathF.Round(System.Math.Clamp(value, 0f, 1f) * 255f), 0, 255);
}
